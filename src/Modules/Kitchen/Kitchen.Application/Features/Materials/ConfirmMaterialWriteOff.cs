using BuildingBlocks;
using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Lines;
using Kitchen.Application.Features.Production;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.WriteOffs;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Materials;

/// <summary>KM-4: confirm a Draft write-off - an SA on the store; with a line it is that line's waste (retained first, then
/// shared); without, it takes shared stock only. Lock order: kitchen row → readiness lock → the contract's writes.</summary>
internal sealed class ConfirmMaterialWriteOffHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ICurrentUser currentUser,
    TimeProvider time) : ICommandHandler<ConfirmMaterialWriteOffCommand, MaterialWriteOffSummary>
{
    public async Task<Result<MaterialWriteOffSummary>> HandleAsync(ConfirmMaterialWriteOffCommand command, CancellationToken ct = default)
    {
        MaterialWriteOff? wo = await db.MaterialWriteOffs.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(w => w.Id == command.Id, ct);
        if (wo is null)
        {
            return MaterialWriteOffErrors.NotFound;
        }


        await KitchenReadinessLock.AcquireAsync(db, ct);
        if (wo.Status != Domain.Enums.DocumentStatus.Draft)
        {
            return MaterialWriteOffErrors.NotDraft;
        }

        ProductionLine? line = wo.LineId is { } lineId ? await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(l => l.Id == lineId, ct) : null;

        // A line's materials live in its own warehouse; a write-off with no line uses the default kitchen warehouse (A6).
        Guid? warehouseId = line?.WarehouseId ?? await KitchenWarehouseList.DefaultAsync(db, ct);
        if (warehouseId is null)
        {
            return SupplyErrors.StoreMissing;
        }

        List<MaterialWriteOffLine> draft = await db.MaterialWriteOffLines.Where(l => l.WriteOffId == wo.Id).ToListAsync(ct);
        if (draft.Count == 0)
        {
            return MaterialWriteOffErrors.NoItems;
        }

        // The draft rows are replaced by the posted ones (with their values) - a Draft's lines are configuration (BR-007 exception, K6/K7).
        db.MaterialWriteOffLines.RemoveRange(draft);
        Result posted = await LineClosing.WriteOffAsync(
            db, stock, warehouseId.Value, wo, line, [.. draft.Select(d => new MaterialQtyInput(d.ItemId, d.Qty))], Guid.TryParse(currentUser.UserId, out Guid e) ? e : null,
            time.GetUtcNow().UtcDateTime, ct);
        if (posted.IsFailure)
        {
            return posted.Error;
        }

        await db.SaveChangesAsync(ct);
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, ct);
        await db.SaveChangesAsync(ct);
        return CostVisibility.Redact((await MaterialReads.WriteOffsAsync(db, kitchenContext, stock, db.MaterialWriteOffs.Where(w => w.Id == wo.Id), ct))[0], CostVisibility.Visible(currentUser));
    }
}
