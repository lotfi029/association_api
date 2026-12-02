using BuildingBlocks;
using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Production;
using Kitchen.Contracts;
using Kitchen.Contracts.Dev;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Dev;

/// <summary>KD-8 (Development only): see <see cref="KitchenDevLineTransferCommand"/>. Never mapped outside Development.
/// Lock order as the user routes: kitchen row → readiness lock → writes.</summary>
internal sealed class KitchenDevLineTransferHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, TimeProvider time)
    : ICommandHandler<KitchenDevLineTransferCommand, MaterialRequestSummary>
{
    public async Task<Result<MaterialRequestSummary>> HandleAsync(KitchenDevLineTransferCommand command, CancellationToken ct = default)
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
        if (!line.IsApproved)
        {
            return LineErrors.NotApproved;
        }

        KitchenStoreInfo? store = await stock.GetStoreAsync(line.KitchenId, ct);
        if (store is null)
        {
            return SupplyErrors.StoreMissing;
        }

        if (command.SourceWarehouseId == store.WarehouseId)
        {
            return SupplyErrors.SourceIsStore;
        }

        Dictionary<Guid, LineSupplyState> states = await LineReadiness.AllocateAsync(db, stock, purchaseOrders, line.KitchenId, store.WarehouseId, null, ct);
        if (!states.TryGetValue(line.Id, out LineSupplyState? state))
        {
            return LineErrors.NotOpen;
        }

        IReadOnlyList<KitchenWarehouseBalance> mains = await stock.GetWarehouseBalancesAsync([.. state.Items.Select(i => i.ItemId)], ct);
        List<(Guid ItemId, decimal Qty)> transfer = [.. state.Items
            .Select(i => (i.ItemId, Qty: Math.Min(i.Need, mains.Where(m => m.WarehouseId == command.SourceWarehouseId && m.ItemId == i.ItemId).Sum(m => m.Qty))))
            .Where(t => t.Qty > 0)];
        if (transfer.Count == 0)
        {
            return SupplyErrors.NothingToRequest;
        }

        string number = await DocumentNumbering.NextAsync(db, "kmr_number_seq", "KMR", 6, ct);
        Result<MaterialRequest> created = MaterialRequest.Create(number, line.KitchenId, line.SeasonId, line.Id, null, command.SourceWarehouseId, line.PlannedDate, "dev transfer");
        if (created.IsFailure)
        {
            return created.Error;
        }

        MaterialRequest request = created.Value!;
        db.MaterialRequests.Add(request);
        Dictionary<Guid, MaterialRequestLine> rows = [];
        foreach ((Guid itemId, decimal qty) in transfer)
        {
            Result<MaterialRequestLine> row = MaterialRequestLine.Create(request.Id, itemId, qty, 0);
            if (row.IsFailure)
            {
                return row.Error;
            }

            db.MaterialRequestLines.Add(row.Value!);
            rows[itemId] = row.Value!;
        }

        Result<KitchenPostedDoc> doc = await stock.CreateTransferRequestAsync(
            db, command.SourceWarehouseId, store.WarehouseId, [.. transfer.Select(t => new KitchenStockLine(t.ItemId, t.Qty))],
            new KitchenDocRef(line.KitchenId, line.SeasonId, line.RequestId, line.Id, MaterialRequester.TransferRefType, request.Id, request.Number), ct);
        if (doc.IsFailure)
        {
            return doc.Error;
        }

        foreach (KitchenPostedLine posted in doc.Value!.Lines)
        {
            rows.GetValueOrDefault(posted.ItemId)?.LinkTransferLine(posted.DocumentLineId);
        }

        Result submitted = request.Submit(doc.Value.DocumentId, doc.Value.Number, time.GetUtcNow().UtcDateTime);
        if (submitted.IsFailure)
        {
            return submitted.Error;
        }

        await db.SaveChangesAsync(ct);
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, line.KitchenId, ct);
        await db.SaveChangesAsync(ct);
        return (await MaterialRequestReads.SummariesAsync(db, kitchenContext, stock, purchaseOrders, db.MaterialRequests.Where(r => r.Id == request.Id), ct))[0];
    }
}
