using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Application.Features.Families;
using Finance.Application.Features.Parties;
using Finance.Contracts;
using Finance.Contracts.Parties;
using Finance.Domain.Enums;
using Finance.Domain.Parties;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Reports;

// PTY phase 5: the three party reports (Finance.Reports.View; CSV with Finance.Reports.Export, checked by the endpoint before
// the query). Every read is fund-scoped (ApplyFundScope) - a report shows the funds in the caller's scope only. A fixed
// number of queries per report: the ledger rows, funds, then one call per directory.

internal sealed class GetPartyBalancesReportValidator : AbstractValidator<GetPartyBalancesReportQuery>
{
    public GetPartyBalancesReportValidator() =>
        RuleFor(q => q.Type).Must(t => t is null || PartyTypes.TryParse(t, out _)).WithMessage("نوع الطرف غير معروف.");
}

/// <summary>«أرصدة الكفلاء»: every non-zero pocket of every party of <c>type</c> (default Sponsor) on <c>asOf</c> (default
/// today), one line per (party, fund, sponsorship), ordered by name (ordinal), account number, fund, sponsorship.</summary>
internal sealed class GetPartyBalancesReportHandler(
    FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, ISupplierDirectory suppliers, IFamilyDirectory families,
    ISponsorPocketDirectory sponsorships) : IQueryHandler<GetPartyBalancesReportQuery, PartyBalancesReport>
{
    public async Task<Result<PartyBalancesReport>> HandleAsync(GetPartyBalancesReportQuery query, CancellationToken ct = default)
    {
        PartyType type = PartyTypes.TryParse(query.Type, out PartyType t) ? t : PartyType.Sponsor;
        DateOnly asOf = query.AsOf ?? OrganizationCalendar.Today(timeProvider);

        var pockets = await db.PartyLedger.AsNoTracking().ApplyFundScope(fundContext)
            .Where(e => e.Date <= asOf && (query.FundId == null || e.FundId == query.FundId))
            .Join(db.PartyAccounts.AsNoTracking().Where(a => a.PartyType == type), e => e.PartyAccountId, a => a.Id,
                (e, a) => new { e.PartyAccountId, a.Number, a.PartyId, e.FundId, e.SponsorshipId, e.Direction, e.Amount })
            .GroupBy(x => new { x.PartyAccountId, x.Number, x.PartyId, x.FundId, x.SponsorshipId })
            .Select(g => new
            {
                g.Key.PartyAccountId,
                g.Key.Number,
                g.Key.PartyId,
                g.Key.FundId,
                g.Key.SponsorshipId,
                Balance = g.Sum(x => x.Direction == PartyDirection.In ? x.Amount : -x.Amount),
            })
            .ToListAsync(ct);
        pockets = [.. pockets.Where(p => p.Balance != 0)];

        Guid[] fundIds = [.. pockets.Select(p => p.FundId).Distinct()];
        Dictionary<Guid, string> funds = await db.Funds.AsNoTracking().Where(f => fundIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.NameAr, ct);
        Guid[] sponsorshipIds = [.. pockets.Select(p => p.SponsorshipId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> numbers = sponsorshipIds.Length == 0 ? []
            : (await sponsorships.GetAsync(sponsorshipIds, ct)).DistinctBy(r => r.SponsorshipId).ToDictionary(r => r.SponsorshipId, r => r.Number);
        Dictionary<(PartyType Type, Guid? Id), string> names = await PartyNames.ResolveAsync(
            suppliers, families, pockets.Select(p => (type, p.PartyId)), ct);

        List<PartyBalanceLine> lines = [.. pockets
            .Select(p => new PartyBalanceLine(
                p.PartyAccountId, p.Number, p.PartyId, PartyNames.Of(names, type, p.PartyId), p.FundId, funds.GetValueOrDefault(p.FundId) ?? string.Empty,
                p.SponsorshipId, p.SponsorshipId is Guid s ? numbers.GetValueOrDefault(s) : null, p.Balance))
            .OrderBy(l => l.NameAr, StringComparer.Ordinal).ThenBy(l => l.Number, StringComparer.Ordinal)
            .ThenBy(l => l.FundNameAr, StringComparer.Ordinal).ThenBy(l => l.SponsorshipId is not null)
            .ThenBy(l => l.SponsorshipNumber, StringComparer.Ordinal).ThenBy(l => l.SponsorshipId)];
        return Result.Success(new PartyBalancesReport(asOf, type.ToString(), query.FundId, lines, lines.Sum(l => l.Balance)));
    }
}

internal sealed class GetFamilyReceivedReportValidator : AbstractValidator<GetFamilyReceivedReportQuery>
{
    public GetFamilyReceivedReportValidator() =>
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("From")
            .WithMessage("تاريخ البداية يجب أن يكون قبل تاريخ النهاية.");
}

/// <summary>
/// «ما صُرف للأسر»: per family, what it received in the period (default this month to today), from the read its page uses
/// (<see cref="FamilyPaymentReader"/>), so both give the same total: posted documents dated in the period, without loans and
/// without a reversed document, whenever it was reversed. Grouped by the payer of each document: the program whose pocket
/// paid, else its non-family party lines (one sponsor, the association, or Mixed); a document with neither is the association's.
/// </summary>
internal sealed class GetFamilyReceivedReportHandler(
    FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, ISupplierDirectory suppliers, IFamilyDirectory families,
    ISponsorPocketDirectory sponsorships, INeedDirectory needs, ISponsorOrderLineDirectory orderLines, ICurrentUser currentUser)
    : IQueryHandler<GetFamilyReceivedReportQuery, FamilyReceivedReport>
{
    public async Task<Result<FamilyReceivedReport>> HandleAsync(GetFamilyReceivedReportQuery query, CancellationToken ct = default)
    {
        DateOnly to = query.To ?? OrganizationCalendar.Today(timeProvider);
        DateOnly from = query.From ?? new DateOnly(to.Year, to.Month, 1);

        // Finance.Reports.View gates the route and shows amounts, so the read is always fund-scoped.
        IReadOnlyList<Guid>? household = query.FamilyId is Guid family ? await families.GetHouseholdIdsAsync(family, ct) : null;
        List<FamilyPaymentRow> rows = [.. (await new FamilyPaymentReader(db, families, needs, orderLines, currentUser)
                .ReadAsync(PartyMoneyView.FundScopedWithAmounts(fundContext), household, from, to, countedOnly: true, ct))
            .Where(r => !r.IsLoan)];

        Guid[] txIds = [.. rows.Select(r => r.TransactionId).Distinct()];
        var payers = txIds.Length == 0 ? []
            : await db.TransactionPartyLines.AsNoTracking()
                .Where(l => txIds.Contains(l.TransactionId) && l.PartyType != PartyType.Family)
                .Select(l => new { l.TransactionId, l.PartyType, l.PartyId, l.SponsorshipId })
                .Distinct()
                .ToListAsync(ct);

        Dictionary<(PartyType Type, Guid? Id), string> names = await PartyNames.ResolveAsync(suppliers, families,
            payers.Select(p => (p.PartyType, p.PartyId)).Concat(rows.Select(r => (PartyType.Family, (Guid?)r.FamilyId))), ct);
        Guid[] familyIds = [.. rows.Select(r => r.FamilyId).Distinct()];
        Dictionary<Guid, string> familyNumbers = familyIds.Length == 0 ? []
            : (await families.GetAsync(familyIds, ct)).ToDictionary(f => f.Id, f => f.Number);
        Guid[] sponsorshipIds = [.. payers.Select(p => p.SponsorshipId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> numbers = sponsorshipIds.Length == 0 ? []
            : (await sponsorships.GetAsync(sponsorshipIds, ct)).DistinctBy(r => r.SponsorshipId).ToDictionary(r => r.SponsorshipId, r => r.Number);

        Guid[] fundIds = [.. rows.Select(r => r.FundId).Distinct()];
        var programs = await db.Funds.AsNoTracking().ApplyFundScope(fundContext).Where(f => fundIds.Contains(f.Id) && f.ParentFundId != null)
            .Select(f => new { f.Id, f.Code, f.NameAr }).ToDictionaryAsync(f => f.Id, ct);

        (Guid? Sponsorship, string? Number, string PayerType, string PayerNameAr) Payer(Guid tx, Guid fundId)
        {
            if (programs.TryGetValue(fundId, out var program))
            {
                return (null, program.Code, "Program", program.NameAr);
            }

            var mine = payers.Where(p => p.TransactionId == tx).ToList();
            Guid?[] sps = [.. mine.Select(p => p.SponsorshipId).Where(s => s is not null).Distinct()];
            var parties = mine.Select(p => (p.PartyType, p.PartyId)).Distinct().ToList();
            Guid? sponsorship = sps.Length == 1 ? sps[0] : null;
            string? number = sponsorship is Guid one ? numbers.GetValueOrDefault(one) : null;
            return parties.Count switch
            {
                0 => (sponsorship, number, PartyType.Association.ToString(), PartyTypes.AssociationNameAr),
                1 => (sponsorship, number, parties[0].PartyType.ToString(), PartyNames.Of(names, parties[0].PartyType, parties[0].PartyId)),
                _ => (sponsorship, number, "Mixed", string.Join("، ", parties.Select(p => PartyNames.Of(names, p.PartyType, p.PartyId)).Distinct(StringComparer.Ordinal))),
            };
        }

        List<FamilyReceivedLine> lines = [.. rows
            .Select(r => (r.FamilyId, Payer: Payer(r.TransactionId, r.FundId), r.Amount))
            .GroupBy(x => (x.FamilyId, x.Payer))
            .Select(g => new FamilyReceivedLine(
                g.Key.FamilyId, familyNumbers.GetValueOrDefault(g.Key.FamilyId) ?? string.Empty, PartyNames.Of(names, PartyType.Family, g.Key.FamilyId),
                g.Key.Payer.Sponsorship, g.Key.Payer.Number,
                g.Key.Payer.PayerType, g.Key.Payer.PayerNameAr, g.Sum(x => x.Amount)))
            .OrderBy(l => l.FamilyNameAr, StringComparer.Ordinal).ThenBy(l => l.FamilyId)
            .ThenBy(l => l.SponsorshipNumber, StringComparer.Ordinal).ThenBy(l => l.PayerNameAr, StringComparer.Ordinal)];
        return Result.Success(new FamilyReceivedReport(from, to, query.FamilyId, lines, lines.Sum(l => l.Amount)));
    }
}

/// <summary>«أموال الجمعية»: the association's pocket in each fund in scope on <c>asOf</c> (default today) - every fund in
/// scope is listed, a fund with no association movement at zero.</summary>
internal sealed class GetAssociationMoneyReportHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider)
    : IQueryHandler<GetAssociationMoneyReportQuery, AssociationMoneyReport>
{
    public async Task<Result<AssociationMoneyReport>> HandleAsync(GetAssociationMoneyReportQuery query, CancellationToken ct = default)
    {
        DateOnly asOf = query.AsOf ?? OrganizationCalendar.Today(timeProvider);
        Dictionary<Guid, decimal> balances = await db.PartyLedger.AsNoTracking().ApplyFundScope(fundContext)
            .Where(e => e.Date <= asOf)
            .Join(db.PartyAccounts.AsNoTracking().Where(a => a.PartyType == PartyType.Association), e => e.PartyAccountId, a => a.Id, (e, a) => e)
            .GroupBy(e => e.FundId)
            .Select(g => new { FundId = g.Key, Balance = g.Sum(e => e.Direction == PartyDirection.In ? e.Amount : -e.Amount) })
            .ToDictionaryAsync(x => x.FundId, x => x.Balance, ct);
        var funds = await db.Funds.AsNoTracking().ApplyFundScope(fundContext)
            .OrderBy(f => f.NameAr).ThenBy(f => f.Id)
            .Select(f => new { f.Id, f.NameAr, f.Kind })
            .ToListAsync(ct);

        List<AssociationMoneyLine> lines = [.. funds
            .Select(f => new AssociationMoneyLine(f.Id, f.NameAr, f.Kind.ToString(), balances.GetValueOrDefault(f.Id)))
            .OrderBy(l => l.FundNameAr, StringComparer.Ordinal).ThenBy(l => l.FundId)];
        return Result.Success(new AssociationMoneyReport(asOf, lines, lines.Sum(l => l.Balance)));
    }
}
