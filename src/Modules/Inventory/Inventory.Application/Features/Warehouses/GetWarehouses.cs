using BuildingBlocks.Messaging;
using Finance.Contracts.Funds;
using FluentValidation;
using Inventory.Contracts.Warehouses;
using Inventory.Domain.Enums;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Warehouses;

internal sealed class GetWarehousesValidator : AbstractValidator<GetWarehousesQuery>
{
    public GetWarehousesValidator() => RuleFor(q => q.Kind).Must(WarehouseKinds.IsValid).WithMessage(WarehouseKinds.InvalidMessage);
}

/// <summary>Inventory.Warehouses.View - the warehouse master list, not warehouse-scoped (N2). KS-A1
/// (S2): <c>kind</c> Main (default) | Kitchen | All and an optional <c>kitchenId</c>; each row names its
/// kitchen (<see cref="IKitchenDirectory"/>) when it is a kitchen store.</summary>
internal sealed class GetWarehousesHandler(InventoryDbContext db, IKitchenDirectory kitchens, IFundDirectory funds) : IQueryHandler<GetWarehousesQuery, IReadOnlyList<WarehouseSummary>>
{
    public async Task<Result<IReadOnlyList<WarehouseSummary>>> HandleAsync(GetWarehousesQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Warehouses.Warehouse> warehouses = db.Warehouses;
        if (!query.IncludeInactive)
        {
            warehouses = warehouses.Where(w => w.IsActive);
        }

        warehouses = query.KitchenId is { } kitchenId
            ? warehouses.Where(w => w.KitchenId == kitchenId)
            : WarehouseKinds.Parse(query.Kind) switch
            {
                WarehouseKind.Main => warehouses.Where(w => w.KitchenId == null),
                WarehouseKind.Kitchen => warehouses.Where(w => w.KitchenId != null),
                _ => warehouses,
            };

        var rows = await warehouses
            .OrderBy(w => w.Code).ThenBy(w => w.Id)
            .Select(w => new { w.Id, w.Code, w.NameAr, WarehouseType = w.WarehouseType.ToString(), w.Address, w.Notes, w.IsActive, w.KitchenId, w.RequireReceiving, w.FundId })
            .ToListAsync(ct);

        Guid[] kitchenIds = [.. rows.Where(r => r.KitchenId is not null).Select(r => r.KitchenId!.Value).Distinct()];
        Dictionary<Guid, string> kitchenNames = kitchenIds.Length == 0
            ? []
            : (await kitchens.GetAsync(kitchenIds, ct)).ToDictionary(k => k.Id, k => k.NameAr);

        Guid[] fundIds = [.. rows.Where(r => r.FundId is not null).Select(r => r.FundId!.Value).Distinct()];
        Dictionary<Guid, string> fundNames = fundIds.Length == 0
            ? []
            : (await funds.GetAsync(fundIds, ct)).ToDictionary(f => f.Id, f => f.NameAr);

        List<WarehouseSummary> summaries =
        [
            .. rows.Select(r => new WarehouseSummary(
                r.Id, r.Code, r.NameAr, r.WarehouseType, r.Address, r.Notes, r.IsActive,
                r.KitchenId, r.KitchenId is { } k ? kitchenNames.GetValueOrDefault(k) : null, r.KitchenId is not null, r.RequireReceiving,
                r.FundId, r.FundId is { } f ? fundNames.GetValueOrDefault(f) : null)),
        ];

        return Result.Success<IReadOnlyList<WarehouseSummary>>(summaries);
    }
}
