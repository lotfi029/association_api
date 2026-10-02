using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Validation;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

internal sealed class GetBeneficiariesHandler(BeneficiariesDbContext db) : IQueryHandler<GetBeneficiariesQuery, IReadOnlyList<BeneficiarySummary>>
{
    public async Task<Result<IReadOnlyList<BeneficiarySummary>>> HandleAsync(GetBeneficiariesQuery query, CancellationToken ct = default)
    {
        IQueryable<Beneficiary> beneficiaries = db.Beneficiaries;
        if (!query.IncludeInactive)
        {
            beneficiaries = beneficiaries.Where(b => b.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            // RV3 (INV-F14): escaped like every other search (B1's LikePattern) - % and _ were wildcards.
            string search = LikePattern.Contains(query.SearchText)!;
            beneficiaries = beneficiaries.Where(b =>
                EF.Functions.ILike(b.FullNameAr, search, LikePattern.EscapeChar)
                || b.FullNameEn != null && EF.Functions.ILike(b.FullNameEn, search, LikePattern.EscapeChar)
                || EF.Functions.ILike(b.BeneficiaryNumber, search, LikePattern.EscapeChar)
                || b.NationalId != null && EF.Functions.ILike(b.NationalId, search, LikePattern.EscapeChar));
        }

        PagedList<BeneficiarySummary> summaries = await beneficiaries
            .OrderBy(b => b.BeneficiaryNumber)
            .Select(b => new BeneficiarySummary(
                b.Id, b.BeneficiaryNumber, b.FullNameAr, b.FullNameEn, b.NationalId, b.DateOfBirth, b.Phone,
                b.SocialStatusId, b.CaseTypeId, b.HouseholdSize, b.Address, b.Notes, b.IsActive, b.RegisteredOn))
            .ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging (review decision 5)

        return Result.Success<IReadOnlyList<BeneficiarySummary>>(summaries);
    }
}

internal sealed class GetBeneficiaryHandler(BeneficiariesDbContext db) : IQueryHandler<GetBeneficiaryQuery, BeneficiarySummary>
{
    public async Task<Result<BeneficiarySummary>> HandleAsync(GetBeneficiaryQuery query, CancellationToken ct = default)
    {
        BeneficiarySummary? summary = await db.Beneficiaries
            .Where(b => b.Id == query.Id)
            .Select(b => new BeneficiarySummary(
                b.Id, b.BeneficiaryNumber, b.FullNameAr, b.FullNameEn, b.NationalId, b.DateOfBirth, b.Phone,
                b.SocialStatusId, b.CaseTypeId, b.HouseholdSize, b.Address, b.Notes, b.IsActive, b.RegisteredOn))
            .FirstOrDefaultAsync(ct);

        return summary is null
            ? Result.Failure<BeneficiarySummary>(BeneficiaryErrors.NotFound)
            : Result.Success(summary);
    }
}

/// <summary>RV6 (review decision 5): optional page/pageSize - absent means the whole list.</summary>
internal sealed class GetBeneficiariesPagingValidator : AbstractValidator<GetBeneficiariesQuery>
{
    public GetBeneficiariesPagingValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}
