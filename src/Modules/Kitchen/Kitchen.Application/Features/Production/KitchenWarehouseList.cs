using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Settings;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

/// <summary>
/// KL-A6 «مخازن المطبخ»: the V3 warehouses a production line may use. Exactly one row is the default. A default change is two
/// saves (clear the old row, then set the new one) because <c>UX_KitchenWarehouses_Default</c> allows one true row at a time.
/// </summary>
internal static class KitchenWarehouseList
{
    public static readonly ProductionLineStatus[] Closed =
        [ProductionLineStatus.Produced, ProductionLineStatus.ClosedShort, ProductionLineStatus.Cancelled];

    /// <summary>Makes the listed warehouse the default (the caller has checked it is on the list).</summary>
    public static async Task MakeDefaultAsync(KitchenDbContext db, Guid warehouseId, CancellationToken ct)
    {
        List<KitchenWarehouse> rows = await db.KitchenWarehouses.ToListAsync(ct);
        KitchenWarehouse? target = rows.FirstOrDefault(r => r.WarehouseId == warehouseId);
        if (target is null || target.IsDefault)
        {
            return;
        }

        foreach (KitchenWarehouse r in rows.Where(r => r.IsDefault))
        {
            r.SetDefault(false);
        }

        await db.SaveChangesAsync(ct);
        target.SetDefault(true);
    }

    /// <summary>KL-A6: the default kitchen warehouse (null while the list is empty).</summary>
    public static Task<Guid?> DefaultAsync(KitchenDbContext db, CancellationToken ct) =>
        db.KitchenWarehouses.AsNoTracking().Where(w => w.IsDefault).Select(w => (Guid?)w.WarehouseId).FirstOrDefaultAsync(ct);

    /// <summary>KL-A6: the asked warehouse when it is on the list, else the default (null = not on the list / list empty).</summary>
    public static async Task<Result<Guid?>> ResolveAsync(KitchenDbContext db, Guid? warehouseId, CancellationToken ct)
    {
        if (warehouseId is not { } w)
        {
            return await DefaultAsync(db, ct);
        }

        // A write (inside the command's transaction) holds the list key so a concurrent removal can't slip in; a read has no
        // transaction and needs no lock.
        if (db.Database.CurrentTransaction is not null)
        {
            await KitchenWarehouseListLock.AcquireAsync(db, ct);
        }

        return await db.KitchenWarehouses.AsNoTracking().AnyAsync(x => x.WarehouseId == w, ct)
            ? w
            : KitchenWarehouseErrors.NotOnList;
    }

    public static Task<List<string>> OpenLinesAsync(KitchenDbContext db, Guid warehouseId, CancellationToken ct) =>
        db.ProductionLines.AsNoTracking()
            .Where(l => l.WarehouseId == warehouseId && !Closed.Contains(l.Status))
            .OrderBy(l => l.Number)
            .Select(l => l.Number)
            .ToListAsync(ct);
}

internal sealed class GetKitchenWarehousesHandler(KitchenDbContext db, IWarehouseDirectory warehouses)
    : IQueryHandler<GetKitchenWarehousesQuery, IReadOnlyList<KitchenWarehouseItem>>
{
    public async Task<Result<IReadOnlyList<KitchenWarehouseItem>>> HandleAsync(GetKitchenWarehousesQuery query, CancellationToken ct = default)
    {
        List<KitchenWarehouse> rows = await db.KitchenWarehouses.AsNoTracking().OrderBy(r => r.SortOrder).ThenBy(r => r.Id).ToListAsync(ct);
        Guid[] ids = [.. rows.Select(r => r.WarehouseId)];
        Dictionary<Guid, int> open = await db.ProductionLines.AsNoTracking()
            .Where(l => l.WarehouseId != null && ids.Contains(l.WarehouseId.Value) && !KitchenWarehouseList.Closed.Contains(l.Status))
            .GroupBy(l => l.WarehouseId!.Value)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var refs = (await warehouses.GetAllAsync("All", ct)).ToDictionary(w => w.Id);
        return rows.Select(r =>
        {
            WarehouseRef? w = refs.GetValueOrDefault(r.WarehouseId);
            return new KitchenWarehouseItem(r.Id, r.WarehouseId, w?.Code, w?.NameAr, w?.IsActive ?? false, r.IsDefault, r.SortOrder,
                open.GetValueOrDefault(r.WarehouseId));
        }).ToList();
    }
}

internal sealed class AddKitchenWarehouseHandler(KitchenDbContext db, IWarehouseDirectory warehouses)
    : ICommandHandler<AddKitchenWarehouseCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddKitchenWarehouseCommand command, CancellationToken ct = default)
    {
        WarehouseRef? w = (await warehouses.GetAllAsync("All", ct)).FirstOrDefault(x => x.Id == command.WarehouseId);
        if (w is null || !w.IsActive || w.IsKitchenStore)
        {
            return KitchenWarehouseErrors.WarehouseInvalid;
        }

        await KitchenWarehouseListLock.AcquireAsync(db, ct);
        List<KitchenWarehouse> rows = await db.KitchenWarehouses.ToListAsync(ct);
        if (rows.Any(r => r.WarehouseId == command.WarehouseId))
        {
            return KitchenWarehouseErrors.AlreadyListed;
        }

        bool makeDefault = rows.Count == 0 || command.MakeDefault;
        if (makeDefault)
        {
            foreach (KitchenWarehouse r in rows.Where(r => r.IsDefault))
            {
                r.SetDefault(false);
            }

            await db.SaveChangesAsync(ct);
        }

        Result<KitchenWarehouse> created = KitchenWarehouse.Create(command.WarehouseId, makeDefault, rows.Count == 0 ? 1 : rows.Max(r => r.SortOrder) + 1);
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.KitchenWarehouses.Add(created.Value!);
        await db.SaveChangesAsync(ct);
        return created.Value!.Id;
    }
}

/// <summary>Removes a row (a BR-007 configuration exception). Refused while an open line uses the warehouse; when the default
/// goes, the first remaining row becomes the default.</summary>
internal sealed class RemoveKitchenWarehouseHandler(KitchenDbContext db) : ICommandHandler<RemoveKitchenWarehouseCommand>
{
    public async Task<Result> HandleAsync(RemoveKitchenWarehouseCommand command, CancellationToken ct = default)
    {
        await KitchenWarehouseListLock.AcquireAsync(db, ct);
        KitchenWarehouse? row = await db.KitchenWarehouses.FirstOrDefaultAsync(r => r.Id == command.Id, ct);
        if (row is null)
        {
            return KitchenWarehouseErrors.NotFound;
        }

        List<string> open = await KitchenWarehouseList.OpenLinesAsync(db, row.WarehouseId, ct);
        if (open.Count > 0)
        {
            return KitchenWarehouseErrors.InUse with { Args = [string.Join("، ", open.Take(10))] };
        }

        bool wasDefault = row.IsDefault;
        db.KitchenWarehouses.Remove(row);
        await db.SaveChangesAsync(ct);
        if (wasDefault)
        {
            KitchenWarehouse? next = await db.KitchenWarehouses.OrderBy(r => r.SortOrder).ThenBy(r => r.Id).FirstOrDefaultAsync(ct);
            if (next is not null)
            {
                next.SetDefault(true);
                await db.SaveChangesAsync(ct);
            }
        }

        return Result.Success();
    }
}

internal sealed class SetDefaultKitchenWarehouseHandler(KitchenDbContext db) : ICommandHandler<SetDefaultKitchenWarehouseCommand>
{
    public async Task<Result> HandleAsync(SetDefaultKitchenWarehouseCommand command, CancellationToken ct = default)
    {
        await KitchenWarehouseListLock.AcquireAsync(db, ct);
        KitchenWarehouse? row = await db.KitchenWarehouses.AsNoTracking().FirstOrDefaultAsync(r => r.Id == command.Id, ct);
        if (row is null)
        {
            return KitchenWarehouseErrors.NotFound;
        }

        await KitchenWarehouseList.MakeDefaultAsync(db, row.WarehouseId, ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
