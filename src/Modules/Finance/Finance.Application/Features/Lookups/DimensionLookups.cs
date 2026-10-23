using Beneficiaries.Contracts;
using BuildingBlocks.Messaging;
using Finance.Contracts.Lookups;
using Finance.Domain.Errors;
using FluentValidation;
using Hr.Contracts;
using Kitchen.Contracts;
using SharedKernel;

namespace Finance.Application.Features.Lookups;

/// <summary>F6: the three dimension pickers - beneficiary, kitchen, season - through the owning modules' Contracts
/// directories (Finance holds no kitchen or beneficiary scope; only names and ids leave those modules). The Kitchen B1
/// <c>GetBeneficiaryLookupHandler</c> shape: ids-mode resolves active AND inactive (an existing document still shows the
/// name), search-mode returns active only, at most 50 rows (default 20).</summary>
internal static class DimensionLookup
{
    public const int MaxIds = 200;

    public static int Take(int take) => Math.Clamp(take <= 0 ? 20 : take, 1, 50);
}

internal sealed class GetFinanceBeneficiaryLookupValidator : AbstractValidator<GetFinanceBeneficiaryLookupQuery>
{
    public GetFinanceBeneficiaryLookupValidator() =>
        RuleFor(q => q.Ids).Must(ids => ids is null || ids.Count <= DimensionLookup.MaxIds).WithMessage("لا يجوز أن تتجاوز المعرّفات 200 معرّفًا.");
}

internal sealed class GetFinanceBeneficiaryLookupHandler(IBeneficiaryDirectory beneficiaries)
    : IQueryHandler<GetFinanceBeneficiaryLookupQuery, IReadOnlyList<FinanceBeneficiaryLookupItem>>
{
    public async Task<Result<IReadOnlyList<FinanceBeneficiaryLookupItem>>> HandleAsync(GetFinanceBeneficiaryLookupQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<BeneficiaryRef> found = query.Ids is { Count: > 0 }
            ? await beneficiaries.GetAsync(query.Ids, ct)
            : await beneficiaries.SearchAsync(query.Search, DimensionLookup.Take(query.Take), activeOnly: true, ct);
        return Result.Success<IReadOnlyList<FinanceBeneficiaryLookupItem>>([.. found.Select(b => new FinanceBeneficiaryLookupItem(b.Id, b.Number, b.FullNameAr, b.IsActive))]);
    }
}

/// <summary>FAM-A6: the sponsorship form's member select. The family is read first through the same directory: unknown → 404
/// <c>Finance.BeneficiaryNotFound</c> (the code the sponsorship create returns, A6-4); inactive or merged (a merged family
/// is always inactive) → <c>[]</c>, so a stale id never breaks the form.</summary>
internal sealed class GetFinanceFamilyMembersLookupHandler(IBeneficiaryDirectory beneficiaries)
    : IQueryHandler<GetFinanceFamilyMembersLookupQuery, IReadOnlyList<FinanceFamilyMemberLookupItem>>
{
    public async Task<Result<IReadOnlyList<FinanceFamilyMemberLookupItem>>> HandleAsync(GetFinanceFamilyMembersLookupQuery query, CancellationToken ct = default)
    {
        BeneficiaryRef? family = (await beneficiaries.GetAsync([query.FamilyId], ct)).FirstOrDefault();
        if (family is null)
        {
            return Result.Failure<IReadOnlyList<FinanceFamilyMemberLookupItem>>(TransactionErrors.BeneficiaryNotFound);
        }

        if (!family.IsActive)
        {
            return Result.Success<IReadOnlyList<FinanceFamilyMemberLookupItem>>([]);
        }

        IReadOnlyList<FamilyMemberRef> members = await beneficiaries.GetFamilyMembersAsync(query.FamilyId, activeOnly: true, ct);
        return Result.Success<IReadOnlyList<FinanceFamilyMemberLookupItem>>([.. members
            .OrderByDescending(m => m.IsOrphan).ThenBy(m => m.Number, StringComparer.Ordinal)
            .Select(m => new FinanceFamilyMemberLookupItem(m.Id, m.Number, m.FullNameAr, m.RelationAr, m.IsOrphan))]);
    }
}

internal sealed class GetFinanceKitchenLookupValidator : AbstractValidator<GetFinanceKitchenLookupQuery>
{
    public GetFinanceKitchenLookupValidator() =>
        RuleFor(q => q.Ids).Must(ids => ids is null || ids.Count <= DimensionLookup.MaxIds).WithMessage("لا يجوز أن تتجاوز المعرّفات 200 معرّفًا.");
}

internal sealed class GetFinanceKitchenLookupHandler(IKitchenDirectory kitchens)
    : IQueryHandler<GetFinanceKitchenLookupQuery, IReadOnlyList<FinanceKitchenLookupItem>>
{
    public async Task<Result<IReadOnlyList<FinanceKitchenLookupItem>>> HandleAsync(GetFinanceKitchenLookupQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<KitchenRef> found = query.Ids is { Count: > 0 }
            ? await kitchens.GetAsync(query.Ids, ct)
            : await kitchens.SearchAsync(query.Search, DimensionLookup.Take(query.Take), activeOnly: true, ct);
        return Result.Success<IReadOnlyList<FinanceKitchenLookupItem>>([.. found.Select(k => new FinanceKitchenLookupItem(k.Id, k.NameAr, k.IsActive))]);
    }
}

internal sealed class GetFinanceSeasonLookupValidator : AbstractValidator<GetFinanceSeasonLookupQuery>
{
    public GetFinanceSeasonLookupValidator() =>
        RuleFor(q => q.Ids).Must(ids => ids is null || ids.Count <= DimensionLookup.MaxIds).WithMessage("لا يجوز أن تتجاوز المعرّفات 200 معرّفًا.");
}

internal sealed class GetFinanceEmployeeLookupValidator : AbstractValidator<GetFinanceEmployeeLookupQuery>
{
    public GetFinanceEmployeeLookupValidator() =>
        RuleFor(q => q.Ids).Must(ids => ids is null || ids.Count <= DimensionLookup.MaxIds).WithMessage("لا يجوز أن تتجاوز المعرّفات 200 معرّفًا.");
}

/// <summary>WA (web chain, G-A1): the fund-access and account-custodian employee picker, through
/// <see cref="IEmployeeDirectory"/> only (names and numbers leave Hr, nothing else). Ids-mode resolves active and
/// inactive; search-mode is active-only.</summary>
internal sealed class GetFinanceEmployeeLookupHandler(IEmployeeDirectory employees)
    : IQueryHandler<GetFinanceEmployeeLookupQuery, IReadOnlyList<EmployeeLookupItem>>
{
    public async Task<Result<IReadOnlyList<EmployeeLookupItem>>> HandleAsync(GetFinanceEmployeeLookupQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<EmployeeDirectoryRef> found = query.Ids is { Count: > 0 }
            ? await employees.GetAsync([.. query.Ids], ct)
            : await employees.SearchAsync(query.Search, DimensionLookup.Take(query.Take), activeOnly: true, ct);
        return Result.Success<IReadOnlyList<EmployeeLookupItem>>([.. found.Select(e => new EmployeeLookupItem(e.Id, e.EmployeeNumber, e.FullNameAr, e.IsActive))]);
    }
}

/// <summary>Seasons: search-mode returns every status (plan §2: a closed season is a valid historic dimension; submit
/// checks existence and that the season is the kitchen's), optionally one kitchen's.</summary>
internal sealed class GetFinanceSeasonLookupHandler(IKitchenSeasonReader seasons)
    : IQueryHandler<GetFinanceSeasonLookupQuery, IReadOnlyList<FinanceSeasonLookupItem>>
{
    public async Task<Result<IReadOnlyList<FinanceSeasonLookupItem>>> HandleAsync(GetFinanceSeasonLookupQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<SeasonRef> found = query.Ids is { Count: > 0 }
            ? await seasons.GetAsync(query.Ids, ct)
            : await seasons.SearchAsync(query.KitchenId, query.Search, DimensionLookup.Take(query.Take), ct);
        return Result.Success<IReadOnlyList<FinanceSeasonLookupItem>>([.. found.Select(s => new FinanceSeasonLookupItem(s.Id, s.Code, s.NameAr, s.KitchenId, s.Status))]);
    }
}
