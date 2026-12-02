using BuildingBlocks;
using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Production;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Lines;

/// <summary>KPW (2026-12-02) «إنتاج»: a ready line moves to «قيد الإنتاج». Lock order: kitchen row → readiness lock → the line.
/// Readiness never touches a line in production, so its stock stays with it until «تم الإنتاج».</summary>
internal sealed class StartProductionLineHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<StartProductionLineCommand, ProductionLineSummary>
{
    public async Task<Result<ProductionLineSummary>> HandleAsync(StartProductionLineCommand command, CancellationToken ct = default)
    {
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(l => l.Id == command.LineId, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, line.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        await KitchenReadinessLock.AcquireAsync(db, line.KitchenId, ct);
        if (await db.ProductionExtras.ApplyKitchenScope(kitchenContext).AnyAsync(x => x.ProductionLineId == line.Id && x.Status == ExtraStatus.PendingApproval, ct))
        {
            return LineErrors.ExtrasPending;
        }

        Result started = line.Start(time.GetUtcNow().UtcDateTime);
        if (started.IsFailure)
        {
            return started.Error;
        }

        await db.SaveChangesAsync(ct);
        return CostVisibility.Redact((await ProductionReads.LinesAsync(db, kitchenContext, db.ProductionLines.Where(l => l.Id == line.Id), ct))[0], CostVisibility.Visible(currentUser));
    }
}

/// <summary>KPW «إنتاج الكل»: every ready line of a request (no pending extra) moves to «قيد الإنتاج»; none ready → 409
/// <c>Line.NothingReady</c>.</summary>
internal sealed class StartProductionRequestHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<StartProductionRequestCommand, IReadOnlyList<ProductionLineSummary>>
{
    public async Task<Result<IReadOnlyList<ProductionLineSummary>>> HandleAsync(StartProductionRequestCommand command, CancellationToken ct = default)
    {
        Guid? kitchenId = await db.ProductionRequests.ApplyKitchenScope(kitchenContext).Where(r => r.Id == command.RequestId).Select(r => (Guid?)r.KitchenId)
            .FirstOrDefaultAsync(ct);
        if (kitchenId is null)
        {
            return ProductionRequestErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, kitchenId.Value, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        await KitchenReadinessLock.AcquireAsync(db, kitchenId.Value, ct);
        List<Guid> pending = await db.ProductionExtras.ApplyKitchenScope(kitchenContext)
            .Where(x => x.Status == ExtraStatus.PendingApproval).Select(x => x.ProductionLineId).ToListAsync(ct);
        List<ProductionLine> ready = await db.ProductionLines.ApplyKitchenScope(kitchenContext)
            .Where(l => l.RequestId == command.RequestId && l.Status == ProductionLineStatus.Ready && !pending.Contains(l.Id)).ToListAsync(ct);
        if (ready.Count == 0)
        {
            return LineErrors.NothingReady;
        }

        DateTime now = time.GetUtcNow().UtcDateTime;
        foreach (ProductionLine line in ready)
        {
            Result started = line.Start(now);
            if (started.IsFailure)
            {
                return started.Error;
            }
        }

        await db.SaveChangesAsync(ct);
        List<Guid> ids = [.. ready.Select(l => l.Id)];
        bool visible = CostVisibility.Visible(currentUser);
        return (await ProductionReads.LinesAsync(db, kitchenContext, db.ProductionLines.Where(l => ids.Contains(l.Id)), ct)).Select(l => CostVisibility.Redact(l, visible)).ToList();
    }
}

/// <summary>KPW «إرجاع للمخزن» (owner decision 1): leftover of a finished line goes back to the kitchen store's shared stock by hand
/// - a <c>Released</c> movement per item, up to what the line still holds (409 <c>Line.ReturnExceedsLeft</c>). Then readiness for the
/// kitchen, so a waiting line may become ready. Lock order: kitchen row → readiness lock → the line's movements.</summary>
internal sealed class ReturnLineLeftoverHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ICurrentUser currentUser,
    TimeProvider time) : ICommandHandler<ReturnLineLeftoverCommand, ProductionLineSummary>
{
    public async Task<Result<ProductionLineSummary>> HandleAsync(ReturnLineLeftoverCommand command, CancellationToken ct = default)
    {
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(l => l.Id == command.LineId, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, line.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        await KitchenReadinessLock.AcquireAsync(db, line.KitchenId, ct);
        if (LineStatusView.Display(line.Status) != ProductionLineStatus.Produced)
        {
            return LineErrors.NotProduced;
        }

        KitchenStoreInfo? store = await stock.GetStoreAsync(line.KitchenId, ct);
        if (store is null)
        {
            return SupplyErrors.StoreMissing;
        }

        var left = (await LineMaterials.BalancesAsync(db, [line.Id], ct)).ToDictionary(b => b.ItemId, b => b.Retained);
        var asked = command.Items.GroupBy(i => i.ItemId).Select(g => (ItemId: g.Key, Qty: g.Sum(i => i.Qty))).Where(i => i.Qty > 0).ToList();
        foreach ((Guid itemId, decimal qty) in asked)
        {
            decimal has = Math.Max(0, left.GetValueOrDefault(itemId));
            if (qty > has)
            {
                string name = (await stock.GetItemsAsync([itemId], ct)).FirstOrDefault()?.NameAr ?? "—";
                return LineErrors.ReturnExceedsLeft with { Args = [name, LineStock.Fmt(has)] };
            }
        }

        DateTime now = time.GetUtcNow().UtcDateTime;
        IReadOnlyDictionary<Guid, decimal> rates = await stock.GetRatesAsync(store.WarehouseId, [.. asked.Select(a => a.ItemId)], ct);
        foreach ((Guid itemId, decimal qty) in asked)
        {
            LineStock.Add(db, line, itemId, LineMaterialKind.Released, qty, decimal.Round(qty * rates.GetValueOrDefault(itemId), 2), null, null,
                nameof(ProductionLine), line.Id, now);
        }

        await db.SaveChangesAsync(ct);
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, line.KitchenId, ct);
        await db.SaveChangesAsync(ct);
        return CostVisibility.Redact((await ProductionReads.LinesAsync(db, kitchenContext, db.ProductionLines.Where(l => l.Id == line.Id), ct))[0], CostVisibility.Visible(currentUser));
    }
}
