using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Inventory.Contracts.Events;
using Inventory.Domain.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SharedKernel;

namespace Inventory.Infrastructure.IntegrationEvents;

/// <summary>
/// SE-4: a sponsor's goods for a Finance program - a Draft donation receipt (supplier = the sponsor) into the program item's
/// warehouse, one line at the contribution's unit value, external reference <c>ProgramDonation</c> / the contribution. The
/// storekeeper submits it as any receipt (moving average, ledger and events unchanged); Finance counts the contribution once it
/// is submitted (<c>IProgramIssueReader.GetDonationsAsync</c>).
/// <para>Idempotent: a document already carrying this contribution (any status) is a no-op. Never throws for a business
/// reason: a missing, inactive or lending item is logged and skipped (a lending item comes in with its units, by hand). Stages
/// only - <c>InboxDedupeDecorator</c> owns the commit.</para>
/// <para><b>AMS0002 (Inventory non-handler list):</b> a system-authored inbox reaction with no caller to scope by.</para>
/// </summary>
internal sealed class ProgramGoodsDonatedHandler(InventoryDbContext db, ILogger<ProgramGoodsDonatedHandler> logger)
    : IIntegrationEventHandler<ProgramGoodsDonated>
{
#pragma warning disable AMS0002 // system inbox reaction (see the class doc)
    public async Task HandleAsync(ProgramGoodsDonated @event, CancellationToken ct)
    {
        if (await db.StockDocuments.AnyAsync(
                d => d.ExternalRefType == ProgramIssueReader.DonationRefType && d.ExternalRefId == @event.ContributionId, ct))
        {
            return;
        }

        var item = await db.Items.Where(i => i.Id == @event.ItemId).Select(i => new { i.StockUomId, i.IsActive, i.IsLendable }).FirstOrDefaultAsync(ct);
        if (item is null || !item.IsActive || item.IsLendable || @event.Quantity <= 0 || @event.UnitValue <= 0)
        {
            logger.LogWarning("Program {ProgramNumber}: goods contribution {ContributionId} not received (item missing, inactive or lendable)",
                @event.ProgramNumber, @event.ContributionId);
            return;
        }

        string number = await DocumentNumbering.NextAsync(db, "doc_pr_seq", $"PR-{@event.PostingDate.Year}", 4, "-", ct);
        StockDocument doc = StockDocument.Create(
                DocType.PurchaseReceipt, number,
                new StockDocument.Header(@event.PostingDate, null, @event.WarehouseId, ReceiptKind.Donation, @event.SupplierId, null, null, null, null,
                    null, @event.ProgramNumber, $"تبرع عيني لبرنامج {@event.ProgramNumber}"),
                null)
            .ValueOrThrow();
        doc.SetExternalRef(ProgramIssueReader.DonationRefType, @event.ContributionId, @event.ProgramNumber).ThrowIfFailed();
        db.StockDocuments.Add(doc);
        db.StockDocumentItems.Add(StockDocumentItem.Create(doc.Id, 1,
            new StockDocumentItem.Input(@event.ItemId, item.StockUomId, @event.Quantity, 1m, @event.UnitValue, null, null, null, null, null, null, null))
            .ValueOrThrow());
    }
#pragma warning restore AMS0002
}
