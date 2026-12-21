using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Needs;
using SharedKernel;

namespace Inventory.Application.Features.Needs;

/// <summary>NWF N2 (04): the stock card's read. 1-200 distinct item ids.</summary>
internal sealed class GetNeedSupplyValidator : AbstractValidator<GetNeedSupplyQuery>
{
    public GetNeedSupplyValidator()
    {
        RuleFor(q => q.ItemIds).NotEmpty().WithMessage("اختر صنفًا واحدًا على الأقل.");
        RuleFor(q => q.ItemIds).Must(l => l is null || l.Count <= NeedPressInput.MaxNeeds).WithMessage("مئتا صنف على الأكثر في الطلب الواحد.");
        RuleFor(q => q.ItemIds).Must(l => l is null || l.All(id => id != Guid.Empty)).WithMessage("معرّف صنف غير صالح.");
    }
}

/// <summary>NWF N2: free stock per item per warehouse and free lendable units (D7: every family warehouse, org-wide by
/// design - <see cref="INeedSupplyReader"/>). No money and no need data: nothing here is health-sensitive.</summary>
internal sealed class GetNeedSupplyHandler(INeedSupplyReader reader) : IQueryHandler<GetNeedSupplyQuery, IReadOnlyList<NeedItemSupply>>
{
    public async Task<Result<IReadOnlyList<NeedItemSupply>>> HandleAsync(GetNeedSupplyQuery query, CancellationToken ct = default) =>
        Result.Success(await reader.GetItemsAsync(query.ItemIds.Distinct().ToList(), ct));
}
