using System.Globalization;
using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Persistence;
using BuildingBlocks.Web.Files;
using Inventory.Application.Features.Documents;
using Inventory.Application.Features.Ordering;
using Inventory.Contracts;
using Inventory.Contracts.Documents;
using Inventory.Contracts.Kitchen;
using Inventory.Domain.Attachments;
using Inventory.Domain.Documents;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Items;
using Inventory.Domain.Lookups;
using Inventory.Domain.Stock;
using Inventory.Domain.Warehouses;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Items;
using Inventory.Infrastructure.Stock;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.KitchenStock;

/// <summary>
/// KV2 ADR-KV2-1: the implementation of <see cref="IKitchenStockPosting"/>. Every write opens an <see cref="InventoryDbContext"/>
/// on the kitchen's connection + transaction (<see cref="KitchenInventoryScope"/>) and goes through <see cref="DocumentPosting"/>
/// only. <b>V6:</b> <see cref="DocumentServices"/> is built from the kitchen caller - <see cref="KitchenCallerWarehouses"/> gives
/// both sides of the kitchen store (the kitchen command already passed its own kitchen scope gate for this kitchen, so the
/// store's managed-from mode never blocks it) and <see cref="KitchenCaller"/> answers the two inventory permissions a kitchen
/// document implies (an adjustment's approval threshold; never OverReceive). <b>AMS0002:</b> the per-method pragmas below
/// are the "caller already scoped it" shape of <c>StockEngine</c> - every caller is a kitchen handler past
/// <c>EnsureKitchenWritableAsync</c> / <c>ApplyKitchenScope</c> for the kitchen whose store (or line document) this is.
/// </summary>
internal sealed class KitchenStockPosting(
    IServiceProvider services, InventoryDbContext ownDb, ICurrentUser user, TimeProvider time, ISupplierDirectory suppliers,
    IFamilyDirectory families, IFileStorage files) : IKitchenStockPosting, IAsyncDisposable
{
    // KV2-K6: once a write of this request opened the kitchen's connection + transaction, every later read joins it too - a
    // read on Inventory's own connection would not see the documents and balances the kitchen transaction just wrote (a fresh
    // ST's status, the store balance after a receive). Before any write there is nothing uncommitted to see.
    private DbContext? _caller;
    private InventoryDbContext? _joined;

    private InventoryDbContext ReadDb
    {
        get
        {
            if (_joined is null && _caller is { Database.CurrentTransaction: not null } c)
            {
                _joined = KitchenInventoryScope.Open(services, c);
            }

            return _joined ?? ownDb;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_joined is not null)
        {
            await _joined.DisposeAsync();
        }
    }

    public const string ConsumptionReasonAr = "استهلاك إنتاج";

#pragma warning disable AMS0002 // the kitchen's own store by kitchen id - see the class doc comment
    public async Task<KitchenStoreInfo?> GetStoreAsync(CancellationToken ct = default) =>
        await ReadDb.Warehouses.AsNoTracking()
            .Where(w => w.IsKitchenStore)
            .Select(w => new KitchenStoreInfo(w.Id, w.Code, w.NameAr, w.IsActive, w.RequireReceiving, w.FundId))
            .FirstOrDefaultAsync(ct);
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // a system step at boot on the one hidden store - see the class doc comment
    public async Task<Result<int>> RetireStoreAsync(DbContext caller, Guid storeWarehouseId, Guid targetWarehouseId, CancellationToken ct = default)
    {
        _caller ??= caller;
        await using InventoryDbContext db = KitchenInventoryScope.Open(services, caller);
        Warehouse? store = await db.Warehouses.FirstOrDefaultAsync(w => w.Id == storeWarehouseId && w.IsKitchenStore, ct);
        if (store is null || !await db.Warehouses.AnyAsync(w => w.Id == targetWarehouseId && w.IsActive && !w.IsKitchenStore, ct))
        {
            return StockErrors.KitchenReturnTargetInvalid;
        }

        PurchaseOrderStatus[] open = [PurchaseOrderStatus.Draft, PurchaseOrderStatus.Sent, PurchaseOrderStatus.PartiallyReceived, PurchaseOrderStatus.KitchenApproved];
        List<Domain.Purchasing.PurchaseOrder> orders = await db.PurchaseOrders
            .Where(o => o.WarehouseId == storeWarehouseId && open.Contains(o.Status)).ToListAsync(ct);
        foreach (Domain.Purchasing.PurchaseOrder order in orders)
        {
            order.MoveToWarehouse(targetWarehouseId);
        }

        store.Deactivate();
        await db.SaveChangesAsync(ct);
        return orders.Count;
    }
#pragma warning restore AMS0002

    public Task<Result<KitchenPostedDoc>> CreateTransferRequestAsync(
        DbContext caller, Guid fromWarehouseId, Guid storeWarehouseId, IReadOnlyList<KitchenStockLine> lines, KitchenDocRef reference, CancellationToken ct = default) =>
        PostAsync(caller, DocType.StockTransfer, fromWarehouseId, storeWarehouseId, storeWarehouseId, null, lines, reference, Mode.Draft, ct);

    public Task<Result<KitchenPostedDoc>> PostTransferInAsync(
        DbContext caller, Guid fromWarehouseId, Guid storeWarehouseId, IReadOnlyList<KitchenStockLine> lines, KitchenDocRef reference, CancellationToken ct = default) =>
        PostAsync(caller, DocType.StockTransfer, fromWarehouseId, storeWarehouseId, storeWarehouseId, null, lines, reference, Mode.Submit, ct);

    public Task<Result<KitchenPostedDoc>> PostConsumptionAsync(
        DbContext caller, Guid storeWarehouseId, IReadOnlyList<KitchenStockLine> lines, KitchenDocRef reference, CancellationToken ct = default) =>
        PostAsync(caller, DocType.StockIssue, storeWarehouseId, null, storeWarehouseId, ConsumptionReasonAr, lines, reference, Mode.Submit, ct);

    public Task<Result<KitchenPostedDoc>> PostWasteAsync(
        DbContext caller, Guid storeWarehouseId, IReadOnlyList<KitchenStockLine> lines, string reason, KitchenDocRef reference, CancellationToken ct = default) =>
        PostAsync(caller, DocType.StockAdjustment, null, storeWarehouseId, storeWarehouseId, reason, lines, reference, Mode.Submit, ct);

#pragma warning disable AMS0002 // the return's target warehouse flag - see the class doc comment
    public async Task<Result<KitchenPostedDoc>> PostReturnAsync(
        DbContext caller, Guid storeWarehouseId, Guid toWarehouseId, IReadOnlyList<KitchenStockLine> lines, KitchenDocRef reference, CancellationToken ct = default)
    {
        // KZ review / KL-A6: the kitchen may return only to another active warehouse that exists (the kitchen caller is granted
        // both sides of the warehouses it names, so this is the only gate).
        var target = await ReadDb.Warehouses.AsNoTracking().Where(w => w.Id == toWarehouseId)
            .Select(w => new { w.IsActive, w.RequireReceiving }).FirstOrDefaultAsync(ct);
        if (target is null || !target.IsActive || toWarehouseId == storeWarehouseId)
        {
            return StockErrors.KitchenReturnTargetInvalid;
        }

        bool twoStep = target.RequireReceiving;
        return await PostAsync(
            caller, DocType.StockTransfer, storeWarehouseId, toWarehouseId, storeWarehouseId, reference.ExternalRefNumber, lines, reference,
            twoStep ? Mode.Dispatch : Mode.Submit, ct);
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // the kitchen's own InTransit transfer into its store - see the class doc comment
    public async Task<Result<KitchenPostedDoc>> ReceiveTransferAsync(
        DbContext caller, Guid documentId, IReadOnlyList<KitchenReceiveLine>? received, string? shortfallReason, CancellationToken ct = default)
    {
        _caller ??= caller;
        await using InventoryDbContext db = KitchenInventoryScope.Open(services, caller);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM inv.\"StockDocuments\" WHERE \"Id\" = {documentId} FOR UPDATE", ct);
        StockDocument? doc = await db.StockDocuments.Where(KitchenDocs.Is).FirstOrDefaultAsync(
            d => d.Id == documentId && d.DocType == DocType.StockTransfer && d.IsActive, ct);
        if (doc is null)
        {
            return StockErrors.DocNotFound;
        }

        DocumentServices s = Services(db, doc.TargetWarehouseId!.Value);
        Result posted = await DocumentPosting.ReceiveAsync(
            s, doc, received?.Select(r => new ReceiveLineInput(r.DocumentLineId, r.ReceivedQty)).ToList(), shortfallReason, ct);
        if (posted.IsFailure)
        {
            return posted.Error;
        }

        await db.SaveChangesAsync(ct);
        return await ReadPostedAsync(db, doc, received: true, ct);
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // the kitchen's own document by id - see the class doc comment
    public async Task<Result<KitchenPostedDoc>> ReceivePurchaseAsync(
        DbContext caller, Guid purchaseOrderId, IReadOnlyList<KitchenPurchaseReceiveLine> lines, string? notes,
        KitchenAttachmentInput? attachment, CancellationToken ct = default)
    {
        _caller ??= caller;
        if (lines.Count == 0 || lines.Any(l => l.Qty <= 0 || l.Rate <= 0))
        {
            return DomainLineError;
        }

        await using InventoryDbContext db = KitchenInventoryScope.Open(services, caller);
        // The PO row lock first (SubmitAsync takes it again, re-entrant): its status and remaining quantity hold until commit.
        await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM inv.\"PurchaseOrders\" WHERE \"Id\" = {purchaseOrderId} FOR UPDATE").ToListAsync(ct);
        var po = await db.PurchaseOrders.AsNoTracking().Where(p => p.Id == purchaseOrderId)
            .Select(p => new { p.Id, p.Number, p.WarehouseId, p.SupplierId, p.Status }).FirstOrDefaultAsync(ct);
        if (po is null)
        {
            return StockErrors.DocNotFound;
        }

        // KL-A6: the Kitchen side checks the PO's warehouse is one of the kitchen warehouses; here it must still be active.
        if (!await db.Warehouses.AnyAsync(w => w.Id == po.WarehouseId && w.IsActive, ct)
            || po.SupplierId is null || po.Status is not (PurchaseOrderStatus.Sent or PurchaseOrderStatus.PartiallyReceived))
        {
            return StockErrors.KitchenPurchaseNotReceivable;
        }

        Guid[] named = [.. lines.Select(l => l.PurchaseOrderLineId).Distinct()];
        var poLines = await db.PurchaseOrderLines.AsNoTracking().Where(l => l.PurchaseOrderId == po.Id && named.Contains(l.Id))
            .Select(l => new { l.Id, l.ProductId, l.UomId }).ToDictionaryAsync(l => l.Id, ct);
        if (named.Length != lines.Count || poLines.Count != named.Length)
        {
            return StockErrors.ReceiptLineNotOnOrder;
        }

        DocumentServices s = Services(db, po.WarehouseId);
        StockDocument.Header header = new(
            OrganizationCalendar.Today(time), null, po.WarehouseId, ReceiptKind.Purchase, po.SupplierId, null, null, null, po.Id, null, po.Number,
            string.IsNullOrWhiteSpace(notes) ? null : notes.Trim());
        Result partyCheck = await DocumentRules.CheckPartiesAsync(s, DocType.PurchaseReceipt, header, atSubmit: false, ct);
        if (partyCheck.IsFailure)
        {
            return partyCheck.Error;
        }

        string number = await DocumentNumber.NextAsync(s, DocType.PurchaseReceipt, ct);
        Result<StockDocument> created = StockDocument.Create(DocType.PurchaseReceipt, number, header, s.EmployeeId);
        if (created.IsFailure)
        {
            return created.Error;
        }

        StockDocument doc = created.Value!;
        db.StockDocuments.Add(doc);
        List<DocumentLineInput> inputs = [.. lines.Select(l => new DocumentLineInput(
            poLines[l.PurchaseOrderLineId].ProductId, poLines[l.PurchaseOrderLineId].UomId, l.Qty, l.Rate, null, null, l.PurchaseOrderLineId, null, false, null, null, l.UpdatePrice))];
        Result<List<StockDocumentItem>> built = await DocumentRules.BuildLinesAsync(s, doc, inputs, ct);
        if (built.IsFailure)
        {
            return built.Error;
        }

        db.StockDocumentItems.AddRange(built.Value!);
        PendingFileWrite pending = default;
        bool hasFile = false;
        if (attachment is not null)
        {
            string extension = Path.GetExtension(attachment.FileName).ToLowerInvariant();
            if (!DocumentNumber.AllowedExtensions.Contains(extension) || !FileSignatures.Matches(extension, attachment.Content))
            {
                return StockErrors.DocAttachmentContentMismatch;
            }

            hasFile = true;
            pending = await files.WriteTempAsync("Inventory", "StockDocument", doc.Id, extension, attachment.Content, ct);
            Result<Attachment> file = Attachment.Create(
                AttachmentOwnerType.StockDocument, doc.Id, AttachmentKind.Proof, attachment.FileName, pending.RelativePath,
                FileSignatures.ContentTypeFor(extension), attachment.Content.LongLength, pending.Sha256, s.EmployeeId ?? Guid.Empty);
            if (file.IsFailure)
            {
                await files.DeleteAsync(pending, ct);
                return file.Error;
            }

            db.Attachments.Add(file.Value!);
        }

        bool saved = false;
        try
        {
            await db.SaveChangesAsync(ct);
            Result posted = await DocumentPosting.SubmitAsync(s, doc, dispatch: false, ct);
            if (posted.IsFailure)
            {
                return posted.Error;
            }

            await db.SaveChangesAsync(ct);
            saved = true;
        }
        finally
        {
            if (hasFile)
            {
                if (saved)
                {
                    files.Commit(pending);
                }
                else
                {
                    await files.DeleteAsync(pending, ct);
                }
            }
        }

        return await ReadPostedAsync(db, doc, received: false, ct);
    }

    public async Task<Result> CancelAsync(DbContext caller, Guid documentId, string reason, CancellationToken ct = default)
    {
        _caller ??= caller;
        await using InventoryDbContext db = KitchenInventoryScope.Open(services, caller);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM inv.\"StockDocuments\" WHERE \"Id\" = {documentId} FOR UPDATE", ct);
        StockDocument? doc = await db.StockDocuments.Where(KitchenDocs.Is).FirstOrDefaultAsync(d => d.Id == documentId, ct);
        if (doc is null)
        {
            return StockErrors.DocNotFound;
        }

        if (!doc.IsActive || doc.Status == DocStatus.Cancelled)
        {
            return Result.Success();
        }

        if (doc.Status == DocStatus.Draft)
        {
            Result deleted = doc.Delete();
            if (deleted.IsSuccess)
            {
                await db.SaveChangesAsync(ct);
            }

            return deleted;
        }

        DocumentServices s = Services(db, doc.SourceWarehouseId ?? doc.TargetWarehouseId!.Value, doc.TargetWarehouseId);
        Result cancelled = await DocumentPosting.CancelAsync(s, doc, reason, ct);
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<IReadOnlyList<KitchenCancelBlocker>> PreviewCancelAsync(IReadOnlyCollection<Guid> documentIds, CancellationToken ct = default)
    {
        if (documentIds.Count == 0)
        {
            return [];
        }

        // KV2-K9: what reversing ALL the documents together would take OUT of each warehouse - every unreversed ledger row of the
        // documents, netted per item and warehouse (a run's SI reversal puts back what a transfer's reversal takes out); only a net
        // outflow above the balance blocks. Several documents can draw the same balance.
        var rows = await ReadDb.StockLedgerEntries.AsNoTracking()
            .Where(e => documentIds.Contains(e.VoucherId) && !e.IsReversal
                && !ReadDb.StockLedgerEntries.Any(r => r.IsReversal && r.ReversalOfId == e.Id))
            .GroupBy(e => new { e.VoucherId, e.ItemId, e.WarehouseId })
            .Select(g => new { g.Key.VoucherId, g.Key.ItemId, g.Key.WarehouseId, Qty = g.Sum(e => e.ActualQty) })
            .ToListAsync(ct);
        var needs = rows.GroupBy(r => (r.ItemId, r.WarehouseId))
            .Select(g => new { g.Key.ItemId, g.Key.WarehouseId, Net = g.Sum(r => r.Qty), Doc = g.Where(r => r.Qty > 0).Select(r => r.VoucherId).FirstOrDefault() })
            .Where(n => n.Net > 0)
            .ToList();
        if (needs.Count == 0)
        {
            return [];
        }

        Dictionary<(Guid, Guid), MovingAverage.State> balances = await StockPoster.ReadAsync(ReadDb, needs.Select(n => (n.ItemId, n.WarehouseId)).Distinct(), ct);
        Dictionary<Guid, string> numbers = await ReadDb.StockDocuments.AsNoTracking().Where(d => documentIds.Contains(d.Id))
            .ToDictionaryAsync(d => d.Id, d => d.Number, ct);
        List<KitchenCancelBlocker> blockers = [];
        foreach (var n in needs)
        {
            decimal available = balances.GetValueOrDefault((n.ItemId, n.WarehouseId)).Qty;
            if (n.Net > available)
            {
                blockers.Add(new KitchenCancelBlocker(n.Doc, numbers.GetValueOrDefault(n.Doc, ""), n.ItemId, n.Net, available));
            }
        }

        return blockers;
    }

    public async Task<IReadOnlyList<KitchenDocInfo>> GetDocumentsAsync(IReadOnlyCollection<Guid> documentIds, CancellationToken ct = default)
    {
        if (documentIds.Count == 0)
        {
            return [];
        }

        List<StockDocument> docs = await ReadDb.StockDocuments.AsNoTracking().Where(d => documentIds.Contains(d.Id)).ToListAsync(ct);
        // KV2-RV (30): every document's lines and dispatch rows in two queries, not two per document.
        Guid[] ids = [.. docs.Select(d => d.Id)];
        ILookup<Guid, StockDocumentItem> items = (await ReadDb.StockDocumentItems.AsNoTracking().Where(l => ids.Contains(l.DocumentId)).ToListAsync(ct))
            .ToLookup(l => l.DocumentId);
        Guid[] transferIds = [.. docs.Where(d => d.DocType == DocType.StockTransfer).Select(d => d.Id)];
        ILookup<Guid, DispatchRow> dispatch = transferIds.Length == 0
            ? Array.Empty<DispatchRow>().ToLookup(r => r.VoucherId)
            : (await ReadDb.StockLedgerEntries.AsNoTracking()
                    .Where(e => transferIds.Contains(e.VoucherId) && e.ActualQty < 0 && !e.IsReversal && e.VoucherLineId != null)
                    .Select(e => new DispatchRow(e.VoucherId, e.VoucherLineId!.Value, e.ActualQty, e.StockValueDifference)).ToListAsync(ct))
                .ToLookup(r => r.VoucherId);
        List<KitchenDocInfo> result = [];
        foreach (StockDocument d in docs)
        {
            KitchenPostedDoc posted = Posted(d, d.DocType == DocType.StockTransfer && d.ReceivedAtUtc != null, [.. items[d.Id].OrderBy(l => l.LineNo)], dispatch[d.Id]);
            result.Add(new KitchenDocInfo(
                d.Id, d.Number, d.DocType.ToString(), d.Status.ToString(), d.SourceWarehouseId, d.TargetWarehouseId, d.KitchenLineId,
                d.ExternalRefType, d.ExternalRefId, d.ShortfallReason, d.SubmittedAtUtc, d.ReceivedAtUtc, posted.Lines));
        }

        return result;
    }

    public async Task<IReadOnlyList<KitchenDocInfo>> GetPurchaseReceiptsAsync(Guid purchaseOrderId, CancellationToken ct = default)
    {
        List<Guid> ids = await ReadDb.StockDocuments.AsNoTracking()
            .Where(d => d.PurchaseOrderId == purchaseOrderId && d.DocType == DocType.PurchaseReceipt
                && (d.Status == DocStatus.Submitted || d.Status == DocStatus.Cancelled))
            .OrderBy(d => d.Id).Select(d => d.Id).ToListAsync(ct);
        return await GetDocumentsAsync(ids, ct);
    }

    public async Task<IReadOnlyList<KitchenStoreBalance>> GetStoreBalancesAsync(Guid storeWarehouseId, IReadOnlyCollection<Guid>? itemIds, CancellationToken ct = default) =>
        await ReadDb.StockBalances.AsNoTracking()
            .Where(b => b.WarehouseId == storeWarehouseId && (itemIds == null || itemIds.Contains(b.ItemId)))
            .Select(b => new KitchenStoreBalance(b.ItemId, b.ActualQty, b.ValuationRate, b.StockValue))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<KitchenWarehouseBalance>> GetWarehouseBalancesAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken ct = default) =>
        itemIds.Count == 0
            ? []
            : await ReadDb.StockBalances.AsNoTracking()
                .Where(b => itemIds.Contains(b.ItemId) && b.ActualQty > 0)
                .Join(ReadDb.Warehouses.Where(w => w.IsActive && !w.IsKitchenStore), b => b.WarehouseId, w => w.Id,
                    (b, w) => new KitchenWarehouseBalance(w.Id, w.NameAr, b.ItemId, b.ActualQty, b.ValuationRate))
                .ToListAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, decimal>> GetRatesAsync(Guid storeWarehouseId, IReadOnlyCollection<Guid> itemIds, CancellationToken ct = default)
    {
        if (itemIds.Count == 0)
        {
            return new Dictionary<Guid, decimal>();
        }

        // KD-8: the kitchen store's own moving-average rate only - never another warehouse's.
        var rows = await ReadDb.StockBalances.AsNoTracking()
            .Where(b => b.WarehouseId == storeWarehouseId && itemIds.Contains(b.ItemId) && b.ValuationRate > 0)
            .Select(b => new { b.ItemId, b.ValuationRate })
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.ItemId, r => r.ValuationRate);
    }
#pragma warning restore AMS0002

    public async Task<IReadOnlyList<KitchenItemRef>> GetItemsAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken ct = default) =>
        itemIds.Count == 0
            ? []
            : await ReadDb.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id))
                .Join(ReadDb.UnitsOfMeasure, i => i.StockUomId, u => u.Id,
                    (i, u) => new KitchenItemRef(i.Id, i.Code, i.NameAr, i.StockUomId, u.AllowsFractions, i.IsTemplate, i.IsActive, u.NameAr))
                .ToListAsync(ct);

    public async Task<decimal?> GetConversionFactorAsync(Guid itemId, Guid uomId, CancellationToken ct = default)
    {
        IReadOnlyDictionary<Guid, ItemConversionData> data = await ItemConversions.LoadManyAsync(ReadDb, [itemId], ct);
        if (!data.TryGetValue(itemId, out ItemConversionData? item))
        {
            return null;
        }

        Result<UomFactor> factor = item.Resolve(uomId);
        return factor.IsSuccess ? factor.Value.Factor : null;
    }

    public const string MealUnitNameAr = "حصة";
    public const string MealGroupNameAr = "وجبات جاهزة";
    public const string MealsInReasonAr = "نقل وجبات جاهزة من الإنتاج";
    public const string MealsOutReasonAr = "إرجاع وجبات جاهزة للإنتاج";

#pragma warning disable AMS0002 // master data (an item, its unit and group) - org-wide by design
    public async Task<Guid> EnsureMealItemAsync(DbContext caller, string mealNameAr, Guid? existingItemId, CancellationToken ct = default)
    {
        _caller ??= caller;
        await using InventoryDbContext db = KitchenInventoryScope.Open(services, caller);
        if (existingItemId is { } known && await db.Items.AnyAsync(i => i.Id == known, ct))
        {
            return known;
        }

        await LookupOrder.LockAsync(db, LookupOrder.UnitsKey, ct);
        string unitKey = UnitNames.Normalize(MealUnitNameAr);
        List<(Guid Id, string NameAr)> units = [.. (await db.UnitsOfMeasure.Select(u => new { u.Id, u.NameAr }).ToListAsync(ct)).Select(u => (u.Id, u.NameAr))];
        Guid unitId = units.FirstOrDefault(u => UnitNames.Normalize(u.NameAr) == unitKey).Id;
        if (unitId == Guid.Empty)
        {
            UnitOfMeasure unit = UnitOfMeasure.Create(await LookupCodes.UnitAsync(db, ct), MealUnitNameAr, null, false).ValueOrThrow();
            unit.SetSortOrder(await LookupOrder.NextAsync(db.UnitsOfMeasure.Select(u => u.SortOrder), ct)).ThrowIfFailed();
            db.UnitsOfMeasure.Add(unit);
            unitId = unit.Id;
        }

        await LookupOrder.LockAsync(db, LookupOrder.GroupsKey, ct);
        Guid groupId = await db.ItemGroups.Where(g => g.ParentId == null && g.NameAr == MealGroupNameAr).Select(g => g.Id).FirstOrDefaultAsync(ct);
        if (groupId == Guid.Empty)
        {
            ItemGroup group = ItemGroup.Create(await LookupCodes.ItemGroupAsync(db, ct), MealGroupNameAr, null).ValueOrThrow();
            group.SetSortOrder(await LookupOrder.NextAsync(db.ItemGroups.Where(g => g.ParentId == null).Select(g => g.SortOrder), ct)).ThrowIfFailed();
            db.ItemGroups.Add(group);
            groupId = group.Id;
        }

        string code = await DocumentNumbering.NextAsync(db, "sku_number_seq", "ITM", 5, "-", ct);
        Item item = Item.CreatePlain(code, mealNameAr, groupId, unitId, null).ValueOrThrow();
        db.Items.Add(item);
        await db.SaveChangesAsync(ct);
        return item.Id;
    }

    public Task<Result<KitchenPostedDoc>> PostMealsInAsync(
        DbContext caller, Guid warehouseId, Guid itemId, decimal qty, decimal? rate, KitchenDocRef reference, CancellationToken ct = default) =>
        PostMealsAsync(caller, warehouseId, itemId, qty, rate, reference with { ExternalRefType = KitchenDocs.MealsInRef }, ct);

    public Task<Result<KitchenPostedDoc>> PostMealsOutAsync(
        DbContext caller, Guid warehouseId, Guid itemId, decimal qty, KitchenDocRef reference, CancellationToken ct = default) =>
        PostMealsAsync(caller, warehouseId, itemId, -qty, null, reference with { ExternalRefType = KitchenDocs.MealsOutRef }, ct);

    /// <summary>One SA on an active ordinary warehouse: +qty (meals in, at <paramref name="rate"/>) or −qty (meals back).</summary>
    private async Task<Result<KitchenPostedDoc>> PostMealsAsync(
        DbContext caller, Guid warehouseId, Guid itemId, decimal signedQty, decimal? rate, KitchenDocRef reference, CancellationToken ct)
    {
        _caller ??= caller;
        if (signedQty == 0)
        {
            return DomainLineError;
        }

        await using InventoryDbContext db = KitchenInventoryScope.Open(services, caller);
        if (!await db.Warehouses.AnyAsync(w => w.Id == warehouseId && w.IsActive && !w.IsKitchenStore, ct))
        {
            return StockErrors.KitchenReturnTargetInvalid;
        }

        DocumentServices s = Services(db, warehouseId);
        await StockPoster.LockKeysAsync(db, [(itemId, warehouseId)], s.NowUtc, ct);
        Dictionary<(Guid, Guid), MovingAverage.State> balances = await StockPoster.ReadAsync(db, [(itemId, warehouseId)], ct);
        decimal system = balances.GetValueOrDefault((itemId, warehouseId)).Qty;
        if (system + signedQty < 0)
        {
            string name = await db.Items.Where(i => i.Id == itemId).Select(i => i.NameAr).FirstOrDefaultAsync(ct) ?? "";
            return StockErrors.KitchenStoreInsufficient with
            {
                Args = [name, (-signedQty).ToString("0.###", CultureInfo.InvariantCulture), system.ToString("0.###", CultureInfo.InvariantCulture)],
            };
        }

        List<DocumentLineInput> inputs = [new(itemId, null, 0, signedQty > 0 ? rate : null, system + signedQty, null, null, null, false, null, null)];
        StockDocument.Header header = new(
            OrganizationCalendar.Today(time), null, warehouseId, null, null, null, null, null, null,
            signedQty > 0 ? MealsInReasonAr : MealsOutReasonAr, reference.ExternalRefNumber, null);
        string number = await DocumentNumber.NextAsync(s, DocType.StockAdjustment, ct);
        Result<StockDocument> created = StockDocument.CreateForKitchen(
            DocType.StockAdjustment, number, header,
            new KitchenReference(reference.LineId, reference.ExternalRefType, reference.ExternalRefId, reference.ExternalRefNumber),
            s.EmployeeId);
        if (created.IsFailure)
        {
            return created.Error;
        }

        StockDocument doc = created.Value!;
        db.StockDocuments.Add(doc);
        Result<List<StockDocumentItem>> built = await DocumentRules.BuildLinesAsync(s, doc, inputs, ct);
        if (built.IsFailure)
        {
            return built.Error;
        }

        db.StockDocumentItems.AddRange(built.Value!);
        await db.SaveChangesAsync(ct);
        Result posted = await DocumentPosting.SubmitAsync(s, doc, dispatch: false, ct);
        if (posted.IsFailure)
        {
            return posted.Error;
        }

        await db.SaveChangesAsync(ct);
        return await ReadPostedAsync(db, doc, received: false, ct);
    }
#pragma warning restore AMS0002

    private enum Mode
    {
        Draft,
        Submit,
        Dispatch,
    }

#pragma warning disable AMS0002 // a new kitchen document on the kitchen's store - see the class doc comment
    private async Task<Result<KitchenPostedDoc>> PostAsync(
        DbContext caller, DocType type, Guid? source, Guid? target, Guid storeWarehouseId, string? reason, IReadOnlyList<KitchenStockLine> lines,
        KitchenDocRef reference, Mode mode, CancellationToken ct)
    {
        _caller ??= caller;
        if (lines.Count == 0 || lines.Any(l => l.Qty <= 0))
        {
            return DomainLineError;
        }

        await using InventoryDbContext db = KitchenInventoryScope.Open(services, caller);
        // KV2-RV (28) / KL-A6: the caller is granted both sides of the warehouses it names, so the contract checks them itself -
        // the line's warehouse exists and is active, and a transfer into it comes from another active warehouse.
        if (!await db.Warehouses.AnyAsync(w => w.Id == storeWarehouseId && w.IsActive, ct))
        {
            return StockErrors.KitchenStoreMismatch;
        }

        if (type == DocType.StockTransfer && target == storeWarehouseId
            && (source == storeWarehouseId || !await db.Warehouses.AnyAsync(w => w.Id == source && w.IsActive, ct)))
        {
            return StockErrors.KitchenTransferSourceInvalid;
        }

        DocumentServices s = Services(db, storeWarehouseId, source, target);
        List<DocumentLineInput> inputs = [.. lines.Select(l => new DocumentLineInput(l.ItemId, null, l.Qty, null, null, null, null, null, false, null, null))];

        if (type == DocType.StockAdjustment)
        {
            // Waste: counted = system − qty, read under the same row locks SubmitAsync takes (no movement can land between).
            Guid[] itemIds = [.. lines.Select(l => l.ItemId).Distinct()];
            await StockPoster.LockKeysAsync(db, itemIds.Select(i => (i, storeWarehouseId)), s.NowUtc, ct);
            Dictionary<(Guid, Guid), MovingAverage.State> balances = await StockPoster.ReadAsync(db, itemIds.Select(i => (i, storeWarehouseId)), ct);
            inputs = [];
            foreach (IGrouping<Guid, KitchenStockLine> group in lines.GroupBy(l => l.ItemId))
            {
                decimal system = balances.GetValueOrDefault((group.Key, storeWarehouseId)).Qty;
                decimal waste = group.Sum(l => l.Qty);
                if (waste > system)
                {
                    string name = await db.Items.Where(i => i.Id == group.Key).Select(i => i.NameAr).FirstOrDefaultAsync(ct) ?? "";
                    return StockErrors.KitchenStoreInsufficient with
                    {
                        Args = [name, waste.ToString("0.###", CultureInfo.InvariantCulture), system.ToString("0.###", CultureInfo.InvariantCulture)],
                    };
                }

                inputs.Add(new DocumentLineInput(group.Key, null, 0, null, system - waste, null, null, null, false, null, null));
            }
        }

        StockDocument.Header header = new(
            OrganizationCalendar.Today(time), source, target, null, null, type == DocType.StockIssue ? IssueTo.Internal : null, null, null, null,
            reason, reference.ExternalRefNumber, null);
        string number = await DocumentNumber.NextAsync(s, type, ct);
        Result<StockDocument> created = StockDocument.CreateForKitchen(
            type, number, header,
            new KitchenReference(reference.LineId, reference.ExternalRefType, reference.ExternalRefId, reference.ExternalRefNumber),
            s.EmployeeId);
        if (created.IsFailure)
        {
            return created.Error;
        }

        StockDocument doc = created.Value!;
        db.StockDocuments.Add(doc);
        Result<List<StockDocumentItem>> built = await DocumentRules.BuildLinesAsync(s, doc, inputs, ct);
        if (built.IsFailure)
        {
            return built.Error;
        }

        db.StockDocumentItems.AddRange(built.Value!);
        await db.SaveChangesAsync(ct);

        if (mode != Mode.Draft)
        {
            Result posted = await DocumentPosting.SubmitAsync(s, doc, dispatch: mode == Mode.Dispatch, ct);
            if (posted.IsFailure)
            {
                return posted.Error;
            }

            await db.SaveChangesAsync(ct);
        }

        return await ReadPostedAsync(db, doc, received: false, ct);
    }
#pragma warning restore AMS0002

    private static readonly Error DomainLineError = Error.BadRequest("KitchenStock.LinesRequired", "A kitchen document needs at least one line with a quantity above zero.");

#pragma warning disable AMS0002 // the document's own lines and ledger rows - see the class doc comment
    private static async Task<Result<KitchenPostedDoc>> ReadPostedAsync(InventoryDbContext db, StockDocument doc, bool received, CancellationToken ct)
    {
        List<StockDocumentItem> items = await db.StockDocumentItems.AsNoTracking().Where(l => l.DocumentId == doc.Id).OrderBy(l => l.LineNo).ToListAsync(ct);
        List<DispatchRow> dispatch = doc.DocType == DocType.StockTransfer
            ? await db.StockLedgerEntries.AsNoTracking()
                .Where(e => e.VoucherId == doc.Id && e.ActualQty < 0 && !e.IsReversal && e.VoucherLineId != null)
                .Select(e => new DispatchRow(e.VoucherId, e.VoucherLineId!.Value, e.ActualQty, e.StockValueDifference)).ToListAsync(ct)
            : [];
        return Posted(doc, received, items, dispatch);
    }
#pragma warning restore AMS0002

    private sealed record DispatchRow(Guid VoucherId, Guid LineId, decimal ActualQty, decimal StockValueDifference);

    /// <summary>A received transfer is valued at the dispatch rate (V3): the rate comes from its own source-side ledger rows.</summary>
    private static KitchenPostedDoc Posted(StockDocument doc, bool received, IReadOnlyList<StockDocumentItem> items, IEnumerable<DispatchRow> dispatch)
    {
        var dispatchRates = dispatch.ToDictionary(e => e.LineId, e => MovingAverage.Round(e.StockValueDifference / e.ActualQty, MovingAverage.RateScale));
        List<KitchenPostedLine> lines = [];
        foreach (StockDocumentItem l in items)
        {
            decimal qty = doc.DocType == DocType.StockAdjustment
                ? Math.Abs((l.SystemQty ?? 0) - (l.CountedQty ?? 0))
                : received ? l.ReceivedQty ?? l.StockQty : l.StockQty;
            decimal rate = dispatchRates.TryGetValue(l.Id, out decimal r) ? r : l.ValuationRate ?? 0;
            decimal value = received || doc.DocType == DocType.StockTransfer
                ? MovingAverage.Round(qty * rate, MovingAverage.ValueScale)
                : l.Amount ?? MovingAverage.Round(qty * rate, MovingAverage.ValueScale);
            lines.Add(new KitchenPostedLine(l.Id, l.ItemId, qty, rate, value, doc.DocType == DocType.StockTransfer ? l.StockQty : null));
        }

        return new KitchenPostedDoc(doc.Id, doc.Number, doc.Status.ToString(), lines);
    }

    private DocumentServices Services(InventoryDbContext db, Guid storeWarehouseId, params Guid?[] others) =>
        new(db, new KitchenCallerWarehouses([storeWarehouseId, .. others.Where(o => o is not null).Select(o => o!.Value)]), new KitchenCaller(user),
            time, suppliers, families);
}

/// <summary>V6: the kitchen caller's warehouse view - both sides of the store (and the other warehouse of its transfer), and
/// nothing else. Built per call; never registered.</summary>
internal sealed class KitchenCallerWarehouses(IReadOnlyCollection<Guid> warehouseIds) : IWarehouseContext
{
    public IReadOnlyCollection<Guid> KeptWarehouseIds { get; } = [.. warehouseIds.Distinct()];

    public bool HasAllWarehouses => false;

    public bool CanOperateAllWarehouses => false;

    public IReadOnlyCollection<Guid> ScopedWarehouseIds => KeptWarehouseIds;
}

/// <summary>V6: the kitchen caller as an Inventory user - its own identity, plus the adjustment approval a kitchen waste
/// posting implies (the kitchen's own waste is never held for an inventory approver). OverReceive is never implied.</summary>
internal sealed class KitchenCaller(ICurrentUser user) : ICurrentUser
{
    public string? UserId => user.UserId;

    public bool IsAuthenticated => user.IsAuthenticated;

    public bool HasPermission(string permission) =>
        permission == InventoryPermissions.Adjustments.Approve || permission != InventoryPermissions.Receipts.OverReceive && user.HasPermission(permission);
}
