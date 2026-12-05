using BuildingBlocks.Messaging;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts;
using Kitchen.Contracts.Dev;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Stock;
using SharedKernel;

namespace Kitchen.Application.Features.Dev;

/// <summary>KV2 (Development only): one call into <see cref="IKitchenStockPosting"/> in a kitchen transaction - the same
/// lock order every kitchen stock handler uses (kitchen row → readiness lock → post).</summary>
internal sealed class KitchenDevStockHandler(KitchenDbContext db, IKitchenStockPosting stock)
    : ICommandHandler<KitchenDevStockCommand, KitchenDevStockResult>
{
    public async Task<Result<KitchenDevStockResult>> HandleAsync(KitchenDevStockCommand command, CancellationToken ct = default)
    {
        await KitchenReadinessLock.AcquireAsync(db, ct);
        Result<Guid> store = await KitchenStore.ResolveAsync(stock, ct);
        if (store.IsFailure)
        {
            return store.Error;
        }

        await db.SaveChangesAsync(ct);
        List<KitchenStockLine> lines = [.. (command.Lines ?? []).Select(l => new KitchenStockLine(l.Id, l.Qty))];
        KitchenDocRef reference = new(null, $"KitchenDev.{command.Op}", Guid.CreateVersion7(), "KPROOF-KV2");
        Result<KitchenPostedDoc> posted;
        switch (command.Op)
        {
            case "transfer-request":
                posted = await stock.CreateTransferRequestAsync(db, command.WarehouseId ?? Guid.Empty, store.Value, lines, reference, ct);
                break;
            case "receive":
                posted = await stock.ReceiveTransferAsync(
                    db, command.DocumentId ?? Guid.Empty, command.Lines?.Select(l => new KitchenReceiveLine(l.Id, l.Qty)).ToList(), command.Reason, ct);
                break;
            case "consume":
                posted = await stock.PostConsumptionAsync(db, store.Value, lines, reference, ct);
                break;
            case "waste":
                posted = await stock.PostWasteAsync(db, store.Value, lines, command.Reason ?? "KPROOF هالك", reference, ct);
                break;
            case "return":
                posted = await stock.PostReturnAsync(db, store.Value, command.WarehouseId ?? Guid.Empty, lines, reference, ct);
                break;
            case "cancel":
                Result cancelled = await stock.CancelAsync(db, command.DocumentId ?? Guid.Empty, command.Reason ?? "KPROOF إلغاء", ct);
                return cancelled.IsFailure ? cancelled.Error : new KitchenDevStockResult(command.DocumentId, null, "Cancelled", []);
            default:
                return Error.BadRequest("KitchenDev.UnknownOp", "Unknown op.");
        }

        if (posted.IsFailure)
        {
            return posted.Error;
        }

        KitchenPostedDoc doc = posted.Value!;
        return new KitchenDevStockResult(
            doc.DocumentId, doc.Number, doc.Status,
            [.. doc.Lines.Select(l => new KitchenDevPostedLine(l.DocumentLineId, l.ItemId, l.Qty, l.Rate, l.Value, l.SentQty))]);
    }
}
