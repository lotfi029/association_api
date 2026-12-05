using BuildingBlocks.Messaging;
using Finance.Contracts.Funds;
using FluentValidation;
using Inventory.Contracts.Warehouses;
using Inventory.Domain.Enums;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Warehouses;

internal sealed class GetWarehousesValidator : AbstractValidator<GetWarehousesQuery>
{
    public GetWarehousesValidator() => RuleFor(q => q.Kind).Must(WarehouseKinds.IsValid).WithMessage(WarehouseKinds.InvalidMessage);
}

/// <summary>Inventory.Warehouses.View - the warehouse master list, not warehouse-scoped (N2). <c>kind</c> Main (default) |
/// Kitchen | All and an optional <c>categoryId</c> (D12). Main leaves out the kitchen store and the warehouses of an
/// "outside main stock" category unless that category is named.</summary>
internal sealed class GetWarehousesHandler(InventoryDbContext db, IFundDirectory funds) : IQueryHandler<GetWarehousesQuery, IReadOnlyList<WarehouseSummary>>
{
    public async Task<Result<IReadOnlyList<WarehouseSummary>>> HandleAsync(GetWarehousesQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Warehouses.Warehouse> warehouses = db.Warehouses;
        if (!query.IncludeInactive)
        {
            warehouses = warehouses.Where(w => w.IsActive);
        }

        warehouses = query.CategoryId is { } categoryId
            ? warehouses.Where(w => w.CategoryId == categoryId)
            : WarehouseKinds.Parse(query.Kind) switch
            {
                WarehouseKind.Main => warehouses.Where(w => !w.IsKitchenStore
                    && !db.WarehouseCategories.Any(c => c.Id == w.CategoryId && c.OutsideMainStock)),
                WarehouseKind.Kitchen => warehouses.Where(w => w.IsKitchenStore),
                _ => warehouses,
            };

        var rows = await warehouses
            .OrderBy(w => w.Code).ThenBy(w => w.Id)
            .GroupJoin(db.WarehouseCategories, w => w.CategoryId, c => c.Id, (w, cs) => new { w, cs })
            .SelectMany(x => x.cs.DefaultIfEmpty(), (x, c) => new
            {
                x.w.Id,
                x.w.Code,
                x.w.NameAr,
                WarehouseType = x.w.WarehouseType.ToString(),
                x.w.Address,
                x.w.Notes,
                x.w.IsActive,
                x.w.IsKitchenStore,
                x.w.RequireReceiving,
                x.w.FundId,
                x.w.CategoryId,
                CategoryNameAr = c == null ? null : c.NameAr,
                OutsideMainStock = c != null && c.OutsideMainStock,
            })
            .ToListAsync(ct);

        Guid[] fundIds = [.. rows.Where(r => r.FundId is not null).Select(r => r.FundId!.Value).Distinct()];
        Dictionary<Guid, string> fundNames = fundIds.Length == 0
            ? []
            : (await funds.GetAsync(fundIds, ct)).ToDictionary(f => f.Id, f => f.NameAr);

        List<WarehouseSummary> summaries =
        [
            .. rows.Select(r => new WarehouseSummary(
                r.Id, r.Code, r.NameAr, r.WarehouseType, r.Address, r.Notes, r.IsActive,
                r.IsKitchenStore, r.RequireReceiving, r.FundId, r.FundId is { } f ? fundNames.GetValueOrDefault(f) : null,
                r.CategoryId, r.CategoryNameAr, r.OutsideMainStock)),
        ];

        return Result.Success<IReadOnlyList<WarehouseSummary>>(summaries);
    }
}
