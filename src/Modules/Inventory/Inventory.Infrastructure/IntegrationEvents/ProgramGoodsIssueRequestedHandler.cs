using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Inventory.Contracts.Events;
using Inventory.Domain.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SharedKernel;

namespace Inventory.Infrastructure.IntegrationEvents;

/// <summary>
/// SE-3: an approved goods program order asked for a family issue - a Draft SI (IssueTo = Family) from the program item's
/// warehouse, external reference <c>ProgramOrder</c> / the order group / the order number. The storekeeper submits it as any
/// issue (stock checks, moving average and ledger unchanged); Finance reads its state through <c>IProgramIssueReader</c>.
/// <para>Idempotent: a document already carrying this group (any status) is a no-op (the inbox dedupes too). Never throws for
/// a business reason: an item that is gone or inactive is left out and logged; nothing left → no document. Stages only -
/// <c>InboxDedupeDecorator</c> owns the commit.</para>
/// <para><b>AMS0002 (Inventory non-handler list):</b> a system-authored inbox reaction with no caller to scope by.</para>
/// </summary>
internal sealed class ProgramGoodsIssueRequestedHandler(InventoryDbContext db, ILogger<ProgramGoodsIssueRequestedHandler> logger)
    : IIntegrationEventHandler<ProgramGoodsIssueRequested>
{
#pragma warning disable AMS0002 // system inbox reaction (see the class doc)
    public async Task HandleAsync(ProgramGoodsIssueRequested @event, CancellationToken ct)
    {
        string refType = string.IsNullOrWhiteSpace(@event.SourceType) ? ProgramIssueReader.RefType : @event.SourceType;
        if (await db.StockDocuments.AnyAsync(d => d.ExternalRefType == refType && d.ExternalRefId == @event.GroupId, ct))
        {
            return;
        }

        List<Guid> ids = [.. @event.Lines.Select(l => l.ItemId).Distinct()];
        Dictionary<Guid, Guid> uoms = await db.Items.Where(i => ids.Contains(i.Id) && i.IsActive).ToDictionaryAsync(i => i.Id, i => i.StockUomId, ct);
        List<ProgramGoodsIssueLine> lines = [.. @event.Lines.Where(l => l.Quantity > 0 && uoms.ContainsKey(l.ItemId))];
        if (lines.Count < @event.Lines.Count)
        {
            logger.LogWarning("Program order {OrderNumber}: {Count} issue line(s) left out (item missing or inactive)", @event.OrderNumber, @event.Lines.Count - lines.Count);
        }

        if (lines.Count == 0)
        {
            return;
        }

        string number = await DocumentNumbering.NextAsync(db, "doc_si_seq", $"SI-{@event.PostingDate.Year}", 4, "-", ct);
        StockDocument.Header header = new(@event.PostingDate, @event.WarehouseId, null, null, null, IssueTo.Family, @event.FamilyId, @event.BeneficiaryId, null,
            refType == ProgramIssueReader.RefType ? $"صرف برنامج {@event.OrderNumber}" : $"صرف كفالة {@event.OrderNumber}", @event.OrderNumber, null);

        // SPN-R: a sponsorship need for a sponsor (a donor receiving support) is issued to that supplier, never to a family.
        StockDocument doc = (@event.SupplierId is { } supplierId
                ? StockDocument.CreateForSponsor(number, header, supplierId, null)
                : StockDocument.Create(DocType.StockIssue, number, header, null))
            .ValueOrThrow();
        doc.SetExternalRef(refType, @event.GroupId, @event.OrderNumber).ThrowIfFailed();
        db.StockDocuments.Add(doc);
        int lineNo = 1;
        foreach (ProgramGoodsIssueLine l in lines)
        {
            db.StockDocumentItems.Add(StockDocumentItem.Create(doc.Id, lineNo++,
                new StockDocumentItem.Input(l.ItemId, uoms[l.ItemId], l.Quantity, 1m, null, null, null, null, null, null, null, null)).ValueOrThrow());
        }
    }
#pragma warning restore AMS0002
}
