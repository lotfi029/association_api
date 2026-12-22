using Beneficiaries.Contracts.Needs;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Needs;
using SharedKernel;

namespace Beneficiaries.Application.Features.Needs;

internal sealed class GetNeedStockValidator : AbstractValidator<GetNeedStockQuery>
{
    public GetNeedStockValidator() =>
        RuleFor(q => q.ItemIds).Must(i => i.Count is > 0 and <= 50).WithMessage("اختر من صنف واحد إلى 50 صنفًا.");
}

/// <summary>Inventory.Beneficiaries.View. The same free stock «متاح / غير متاح» is decided by.</summary>
internal sealed class GetNeedStockHandler(INeedSupplyReader supply) : IQueryHandler<GetNeedStockQuery, IReadOnlyList<NeedItemStock>>
{
    public async Task<Result<IReadOnlyList<NeedItemStock>>> HandleAsync(GetNeedStockQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<NeedItemSupply> items = await supply.GetItemsAsync(query.ItemIds, ct);
        return items.Select(i => new NeedItemStock(
            i.ItemId, [.. i.Warehouses.Select(w => new NeedWarehouseStock(w.WarehouseId, w.FreeQty, w.FreeUnits))])).ToList();
    }
}
