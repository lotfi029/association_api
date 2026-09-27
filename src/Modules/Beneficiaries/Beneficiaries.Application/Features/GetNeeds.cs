using Beneficiaries.Contracts;
using Beneficiaries.Domain.Enums;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

internal sealed class GetNeedsByBeneficiaryHandler(BeneficiariesDbContext db)
    : IQueryHandler<GetNeedsByBeneficiaryQuery, IReadOnlyList<NeedSummary>>
{
    public async Task<Result<IReadOnlyList<NeedSummary>>> HandleAsync(GetNeedsByBeneficiaryQuery query, CancellationToken ct = default)
    {
        List<NeedSummary> summaries = await db.BeneficiaryNeeds
            .Where(n => n.BeneficiaryId == query.BeneficiaryId)
            .OrderBy(n => n.StartDate).ThenBy(n => n.Id)
            .Select(n => new NeedSummary(
                n.Id, n.BeneficiaryId, n.ProductId, n.RequiredQuantity, n.Frequency.ToString(),
                n.StartDate, n.EndDate, n.Status.ToString(), n.Notes))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<NeedSummary>>(summaries);
    }
}

internal sealed class GetNeedHandler(BeneficiariesDbContext db) : IQueryHandler<GetNeedQuery, NeedSummary>
{
    public async Task<Result<NeedSummary>> HandleAsync(GetNeedQuery query, CancellationToken ct = default)
    {
        NeedSummary? summary = await db.BeneficiaryNeeds
            .Where(n => n.Id == query.Id)
            .Select(n => new NeedSummary(
                n.Id, n.BeneficiaryId, n.ProductId, n.RequiredQuantity, n.Frequency.ToString(),
                n.StartDate, n.EndDate, n.Status.ToString(), n.Notes))
            .FirstOrDefaultAsync(ct);

        return summary is null ? Result.Failure<NeedSummary>(NeedErrors.NotFound) : Result.Success(summary);
    }
}

/// <summary>B1.2-4/C3: an undefined <c>Status</c> string is a 400 with a field error, not a
/// silently-ignored filter - decided up front here, so the handler never needs its own fallback
/// branch.</summary>
internal sealed class GetNeedsListValidator : AbstractValidator<GetNeedsListQuery>
{
    public GetNeedsListValidator()
    {
        this.ApplyPagingRules(q => q.Page, q => q.PageSize);
        RuleFor(q => q.Status)
            .Must(s => s is null || EnumInput.TryParseDefined<NeedStatus>(s, out _))
            .WithMessage("قيمة الحالة غير صحيحة.");
    }
}

/// <summary>B1.2-4. Joined in-module against <see cref="Beneficiaries.Domain.Beneficiary"/> for the
/// beneficiary's own number/name (both live in this module's schema) - filter/count/order/page on
/// the raw joined tuple, <c>Select</c> into <see cref="NeedListItem"/> last, matching the
/// EF-translation-safety shape <c>GetDistributionReportHandler</c> already established
/// (CLAUDE.md's H17/N9 lesson: never <c>OrderBy</c> after a <c>Select</c> into a bespoke
/// record).</summary>
internal sealed class GetNeedsListHandler(BeneficiariesDbContext db) : IQueryHandler<GetNeedsListQuery, NeedListPage>
{
    public async Task<Result<NeedListPage>> HandleAsync(GetNeedsListQuery query, CancellationToken ct = default)
    {
        NeedStatus? status = null;
        if (query.Status is not null)
        {
            EnumInput.TryParseDefined(query.Status, out NeedStatus parsed); // the validator already guaranteed this succeeds
            status = parsed;
        }

        var joined = db.BeneficiaryNeeds
            .Join(db.Beneficiaries, n => n.BeneficiaryId, b => b.Id, (n, b) => new { n, b })
            .Where(x => query.BeneficiaryId == null || x.n.BeneficiaryId == query.BeneficiaryId)
            .Where(x => query.ProductId == null || x.n.ProductId == query.ProductId)
            .Where(x => status == null || x.n.Status == status);

        int totalCount = await joined.CountAsync(ct);

        List<NeedListItem> items = await joined
            .OrderBy(x => x.n.StartDate).ThenBy(x => x.n.Id)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(x => new NeedListItem(
                x.n.Id, x.n.BeneficiaryId, x.b.BeneficiaryNumber, x.b.FullNameAr, x.n.ProductId,
                x.n.RequiredQuantity, x.n.Frequency.ToString(), x.n.StartDate, x.n.EndDate, x.n.Status.ToString(), x.n.Notes))
            .ToListAsync(ct);

        return Result.Success(new NeedListPage(items, totalCount));
    }
}
