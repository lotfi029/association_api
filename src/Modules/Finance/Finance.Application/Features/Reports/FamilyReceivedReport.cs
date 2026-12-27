using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Application.Features.Families;
using Finance.Contracts;
using Finance.Contracts.Families;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Reports;

internal sealed class GetFamilyReceivedReportValidator : AbstractValidator<GetFamilyReceivedReportQuery>
{
    public GetFamilyReceivedReportValidator() =>
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("From")
            .WithMessage("تاريخ البداية يجب أن يكون قبل تاريخ النهاية.");
}

/// <summary>
/// «ما صُرف للأسر»: per family, what it received in the period (default this month to today), from the read its page uses
/// (<see cref="FamilyPaymentReader"/>), so both give the same total: posted documents dated in the period, without loans and
/// without a reversed document, whenever it was reversed. Grouped by the payer of each document: the program whose pocket paid,
/// else the association.
/// </summary>
internal sealed class GetFamilyReceivedReportHandler(
    FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, IFamilyDirectory families,
    INeedDirectory needs, ISponsorOrderLineDirectory orderLines, ICurrentUser currentUser)
    : IQueryHandler<GetFamilyReceivedReportQuery, FamilyReceivedReport>
{
    public async Task<Result<FamilyReceivedReport>> HandleAsync(GetFamilyReceivedReportQuery query, CancellationToken ct = default)
    {
        DateOnly to = query.To ?? OrganizationCalendar.Today(timeProvider);
        DateOnly from = query.From ?? new DateOnly(to.Year, to.Month, 1);

        // Finance.Reports.View gates the route and shows amounts, so the read is always fund-scoped.
        IReadOnlyList<Guid>? household = query.FamilyId is Guid family ? await families.GetHouseholdIdsAsync(family, ct) : null;
        List<FamilyPaymentRow> rows = [.. (await new FamilyPaymentReader(db, families, needs, orderLines, currentUser)
                .ReadAsync(MoneyView.FundScopedWithAmounts(fundContext), household, from, to, countedOnly: true, ct))
            .Where(r => !r.IsLoan)];

        Guid[] familyIds = [.. rows.Select(r => r.FamilyId).Distinct()];
        Dictionary<Guid, FamilyRef> named = familyIds.Length == 0 ? [] : (await families.GetAsync(familyIds, ct)).ToDictionary(f => f.Id);
        Guid[] fundIds = [.. rows.Select(r => r.FundId).Distinct()];
        var programs = await db.Funds.AsNoTracking().ApplyFundScope(fundContext).Where(f => fundIds.Contains(f.Id) && f.ParentFundId != null)
            .Select(f => new { f.Id, f.Code, f.NameAr }).ToDictionaryAsync(f => f.Id, ct);

        List<FamilyReceivedLine> lines = [.. rows
            .Select(r => (r.FamilyId, Program: programs.GetValueOrDefault(r.FundId), r.Amount))
            .GroupBy(x => (x.FamilyId, x.Program))
            .Select(g => new FamilyReceivedLine(
                g.Key.FamilyId, named.GetValueOrDefault(g.Key.FamilyId)?.Number ?? string.Empty, named.GetValueOrDefault(g.Key.FamilyId)?.FullNameAr ?? string.Empty,
                g.Key.Program?.Code, g.Key.Program is null ? "Association" : "Program", g.Key.Program?.NameAr ?? "الجمعية", g.Sum(x => x.Amount)))
            .OrderBy(l => l.FamilyNameAr, StringComparer.Ordinal).ThenBy(l => l.FamilyId)
            .ThenBy(l => l.SponsorshipNumber, StringComparer.Ordinal)];
        return Result.Success(new FamilyReceivedReport(from, to, query.FamilyId, lines, lines.Sum(l => l.Amount)));
    }
}
