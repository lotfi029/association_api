using Beneficiaries.Contracts;
using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts.Lookups;
using SharedKernel;

namespace Kitchen.Application.Features.Lookups;

internal sealed class GetBeneficiaryLookupValidator : AbstractValidator<GetBeneficiaryLookupQuery>
{
    public GetBeneficiaryLookupValidator() =>
        RuleFor(q => q.Ids).Must(ids => ids is null || ids.Count <= 200).WithMessage("Ids must not contain more than 200 entries.");
}

/// <summary>Kitchen.MealDistributions.View (G1) - lets a Cook resolve beneficiary names for the
/// meal-distribution picker. Dual mode, the OPPOSITE split from
/// <see cref="GetProductLookupHandler"/> only in which id set search restricts to - the RULE is
/// actually identical: <see cref="GetBeneficiaryLookupQuery.Ids"/> non-empty resolves those exact
/// beneficiaries through <see cref="IBeneficiaryDirectory.GetAsync"/> (active AND inactive, an
/// existing distribution row must still show an inactive beneficiary's name); otherwise falls back
/// to <see cref="IBeneficiaryDirectory.SearchAsync"/> against ACTIVE beneficiaries only - an
/// inactive beneficiary is refused at meal-distribution confirm with a 409, so search must never
/// offer one as a new pick.</summary>
internal sealed class GetBeneficiaryLookupHandler(IBeneficiaryDirectory beneficiaryDirectory)
    : IQueryHandler<GetBeneficiaryLookupQuery, IReadOnlyList<BeneficiaryLookupItem>>
{
    public async Task<Result<IReadOnlyList<BeneficiaryLookupItem>>> HandleAsync(GetBeneficiaryLookupQuery query, CancellationToken ct = default)
    {
        if (query.Ids is { Count: > 0 })
        {
            IReadOnlyList<BeneficiaryRef> beneficiaries = await beneficiaryDirectory.GetAsync(query.Ids, ct);
            return Result.Success<IReadOnlyList<BeneficiaryLookupItem>>([.. beneficiaries.Select(ToItem)]);
        }

        int take = Math.Clamp(query.Take <= 0 ? 20 : query.Take, 1, 50);
        IReadOnlyList<BeneficiaryRef> found = await beneficiaryDirectory.SearchAsync(query.Search, take, activeOnly: true, ct);

        return Result.Success<IReadOnlyList<BeneficiaryLookupItem>>([.. found.Select(ToItem)]);
    }

    private static BeneficiaryLookupItem ToItem(BeneficiaryRef b) => new(b.Id, b.Number, b.FullNameAr, b.IsActive);
}
