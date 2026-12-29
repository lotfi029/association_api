using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Validation;
using BuildingBlocks.Web.Files;
using BuildingBlocks.Web.Results;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Documents;
using Inventory.Domain.Attachments;
using Inventory.Domain.Documents;
using Inventory.Domain.Errors;
using Inventory.Domain.Stock;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Stock;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.Documents;

internal sealed class GetDocumentsValidator : AbstractValidator<GetDocumentsQuery>
{
    public GetDocumentsValidator()
    {
        RuleFor(q => q.DocType).Must(t => t is null || DocTypes.TryParse(t, out _)).WithMessage("نوع المستند غير صحيح.");
        RuleFor(q => q.Status).Must(t => t is null || Enum.TryParse(t, true, out DocStatus st) && Enum.IsDefined(st)).WithMessage("الحالة غير صحيحة.");
        RuleFor(q => q.Search).MaximumLength(100);
        RuleFor(q => q.ReceiptKind).Must(k => k is null || Enum.TryParse(k, true, out ReceiptKind rk) && Enum.IsDefined(rk)).WithMessage("نوع الاستلام: شراء أو تبرع.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithMessage("بداية الفترة بعد نهايتها.");
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
    }
}

/// <summary>Any one type (the five routes) or all types (<c>/api/inventory/documents</c>), scoped by warehouse, newest
/// first. The route already checked the type's View permission; "all" keeps only the types the caller may view.</summary>
internal sealed class GetDocumentsHandler(InventoryDbContext db, IWarehouseContext warehouses, ICurrentUser user)
    : IQueryHandler<GetDocumentsQuery, IReadOnlyList<DocumentSummary>>
{
    public async Task<Result<IReadOnlyList<DocumentSummary>>> HandleAsync(GetDocumentsQuery query, CancellationToken ct = default)
    {
        IQueryable<StockDocument> docs = db.StockDocuments.AsNoTracking().ApplyWarehouseScope(warehouses).Where(d => d.IsActive)
            .WhereCreatedByMe(query.CreatedByMe, user, d => d.CreatedByEmployeeId);
        if (DocTypes.TryParse(query.DocType, out DocType type))
        {
            docs = docs.Where(d => d.DocType == type);
        }
        else
        {
            DocType[] visible = [.. Enum.GetValues<DocType>().Where(t => user.HasPermission(DocTypes.For(t).View))];
            docs = docs.Where(d => visible.Contains(d.DocType));
        }

        if (Enum.TryParse(query.Status, true, out DocStatus status))
        {
            docs = docs.Where(d => d.Status == status);
        }

        if (query.Waiting == true)
        {
            docs = docs.Where(d => d.Status == DocStatus.Draft || d.Status == DocStatus.InTransit);
        }

        docs = docs.ApplyWarehouseFilter(query.WarehouseId);
        if (query.From is { } from)
        {
            docs = docs.Where(d => d.PostingDate >= from);
        }

        if (query.To is { } to)
        {
            docs = docs.Where(d => d.PostingDate <= to);
        }

        if (query.SupplierId is { } supplierId)
        {
            docs = docs.Where(d => d.SupplierId == supplierId);
        }

        if (query.FamilyId is { } familyId)
        {
            docs = docs.Where(d => d.FamilyId == familyId);
        }

        if (query.IsReturn is { } isReturn)
        {
            docs = docs.Where(d => d.IsReturn == isReturn);
        }

        if (query.PurchaseOrderId is { } purchaseOrderId)
        {
            docs = docs.Where(d => d.PurchaseOrderId == purchaseOrderId);
        }

        if (query.ItemId is { } itemId)
        {
            docs = docs.Where(d => db.StockDocumentItems.Any(l => l.DocumentId == d.Id
                && db.Items.Any(i => i.Id == l.ItemId && (i.Id == itemId || i.VariantOfId == itemId))));
        }

        if (Enum.TryParse(query.ReceiptKind, true, out ReceiptKind receiptKind))
        {
            docs = docs.Where(d => d.ReceiptKind == receiptKind);
        }

        if (LikePattern.Contains(query.Search) is { } pattern)
        {
            docs = docs.Where(d => EF.Functions.ILike(d.Number, pattern, LikePattern.EscapeChar)
                || d.ReferenceNumber != null && EF.Functions.ILike(d.ReferenceNumber, pattern, LikePattern.EscapeChar));
        }

        PagedList<DocumentSummary> page = await docs
            .OrderByDescending(d => d.PostingDate).ThenByDescending(d => d.CreatedAtUtc).ThenByDescending(d => d.Id)
            .Select(d => new DocumentSummary(
                d.Id, d.Number, d.DocType.ToString(), d.Status.ToString(), d.PostingDate, d.SourceWarehouseId, d.TargetWarehouseId,
                d.ReceiptKind == null ? null : d.ReceiptKind.ToString(), d.SupplierId, d.IssueTo == null ? null : d.IssueTo.ToString(), d.FamilyId,
                d.IsReturn, d.ReturnAgainstId, d.AmendedFromId,
                db.StockDocumentItems.Count(l => l.DocumentId == d.Id),
                db.StockDocumentItems.Where(l => l.DocumentId == d.Id).Sum(l => l.Amount),
                d.CreatedByEmployeeId, d.CreatedAtUtc, d.SubmittedAtUtc, d.Reason))
            .ToPagedListAsync(query.Page, query.PageSize, ct);
        return Result.Success<IReadOnlyList<DocumentSummary>>(await WithWaitsAsync(page, ct));
    }

    /// <summary>association_docs#237: what each row waits for - why a draft cannot be finished, and the caller's own next step (a word
    /// of the document's <c>AllowedActions</c>). The reasons of a page are read together.</summary>
    private async Task<PagedList<DocumentSummary>> WithWaitsAsync(PagedList<DocumentSummary> page, CancellationToken ct)
    {
        List<DocumentSummary> drafts = [.. page.Where(d => d.Status == nameof(DocStatus.Draft))];
        IReadOnlyDictionary<Guid, Error> blocks = await DocumentEffect.BlocksAsync(db, [.. drafts.Select(d => d.Id)], ct);
        HashSet<Guid> twoStep = await DocumentEffect.TwoStepTargetsAsync(
            db, [.. drafts.Where(d => d.DocType == nameof(DocType.StockTransfer)).Select(d => d.TargetWarehouseId).OfType<Guid>()], ct);
        return new PagedList<DocumentSummary>(
            [.. page.Select(d => d with
            {
                TotalValue = PricesShown(d) ? d.TotalValue : null,
                BlockedReason = blocks.TryGetValue(d.Id, out Error? why) ? why.LocalizedMessage() : null,
                NextAction = NextAction(d, blocks.ContainsKey(d.Id), d.TargetWarehouseId is { } target && twoStep.Contains(target)),
            })],
            page.TotalCount);
    }

    // The warehouse as StockDocument.PrimaryWarehouseId: the one the goods leave, else the one they enter.
    private bool PricesShown(DocumentSummary d) => StockPrices.ShownOn(
        user, warehouses, Enum.Parse<DocType>(d.DocType), Enum.Parse<DocStatus>(d.Status), d.SourceWarehouseId ?? d.TargetWarehouseId);

    private string? NextAction(DocumentSummary d, bool blocked, bool twoStep)
    {
        if (d.Status == nameof(DocStatus.InTransit))
        {
            return user.HasPermission(InventoryPermissions.StockEntries.Receive) && d.TargetWarehouseId is { } target && WarehouseScopeGuard.CanOperate(warehouses, target)
                ? "receive"
                : null;
        }

        // As StockDocument.PrimaryWarehouseId: the warehouse the goods leave, else the one they enter.
        if (d.Status != nameof(DocStatus.Draft) || (d.SourceWarehouseId ?? d.TargetWarehouseId) is not { } own || !WarehouseScopeGuard.CanOperate(warehouses, own))
        {
            return null;
        }

        DocType type = Enum.Parse<DocType>(d.DocType);
        DocTypes.Gate gate = DocTypes.For(type);
        if (blocked)
        {
            return user.HasPermission(gate.Create) ? "edit" : null;
        }

        return !user.HasPermission(gate.Submit) ? null : type == DocType.StockTransfer && twoStep ? "dispatch" : "submit";
    }
}

/// <summary>One document of the route's type, visible from either of its warehouses (404 otherwise).</summary>
internal sealed class GetDocumentHandler(
    InventoryDbContext db, IWarehouseContext warehouses, ICurrentUser user, Beneficiaries.Contracts.Needs.INeedDirectory needs)
    : IQueryHandler<GetDocumentQuery, DocumentDetail>
{
    public async Task<Result<DocumentDetail>> HandleAsync(GetDocumentQuery query, CancellationToken ct = default)
    {
        IQueryable<StockDocument> scoped = db.StockDocuments.AsNoTracking().ApplyWarehouseScope(warehouses).Where(x => x.Id == query.Id && x.IsActive);
        if (query.DocType is not null)
        {
            if (!DocTypes.TryParse(query.DocType, out DocType type))
            {
                return Result.Failure<DocumentDetail>(StockErrors.DocNotFound);
            }

            scoped = scoped.Where(x => x.DocType == type);
        }

        StockDocument? d = await scoped.FirstOrDefaultAsync(ct);
        // AF-1 (WC1): by id alone, a type the caller can't view is as unknown as one out of scope - 404, never 403.
        if (d is null || query.DocType is null && !user.HasPermission(DocTypes.For(d.DocType).View))
        {
            return Result.Failure<DocumentDetail>(StockErrors.DocNotFound);
        }

        var lines = await db.StockDocumentItems.AsNoTracking().Where(l => l.DocumentId == d.Id).OrderBy(l => l.LineNo)
            .Join(db.Items, l => l.ItemId, i => i.Id, (l, i) => new { l, i.Code, i.NameAr, i.StockUomId, i.IsLendable })
            .ToListAsync(ct);
        List<DocumentAttachment> attachments = await db.Attachments.AsNoTracking()
            .Where(a => a.OwnerType == AttachmentOwnerType.StockDocument && a.OwnerId == d.Id && a.IsActive)
            .OrderBy(a => a.CreatedAtUtc)
            .Select(a => new DocumentAttachment(a.Id, a.Kind.ToString(), a.OriginalName, a.ContentType, a.SizeBytes, a.UploadedByEmployeeId, a.CreatedAtUtc))
            .ToListAsync(ct);
        bool twoStep = d.DocType == DocType.StockTransfer && await db.Warehouses.AnyAsync(w => w.Id == d.TargetWarehouseId && w.RequireReceiving, ct);
        // INV3-W AF-8: the version a write names in If-Match (the row's xmin, as a string).
        uint version = await db.StockDocuments.AsNoTracking().Where(x => x.Id == d.Id).Select(x => EF.Property<uint>(x, "xmin")).FirstAsync(ct);

        // association_docs#239: what is left to return of each line, and the copy that corrects a cancelled document. A step that could only
        // be refused (nothing is left to return, a second copy) is not offered.
        Dictionary<Guid, decimal> left = [];
        if (d.Status == DocStatus.Submitted && !d.IsReturn && d.DocType is DocType.PurchaseReceipt or DocType.StockIssue)
        {
            Dictionary<Guid, decimal> returned = await DocumentPosting.ReturnedAsync(db, [.. lines.Select(x => x.l.Id)], ct);
            left = lines.ToDictionary(x => x.l.Id, x =>
                d.DocType == DocType.PurchaseReceipt && x.IsLendable ? 0 : Math.Max(0, x.l.StockQty - returned.GetValueOrDefault(x.l.Id)));
        }

        Guid? copyId = d.Status == DocStatus.Cancelled
            ? await db.StockDocuments.Where(x => x.AmendedFromId == d.Id && x.IsActive).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct)
            : null;
        bool copySeen = copyId is not null && await db.StockDocuments.ApplyWarehouseScope(warehouses).AnyAsync(x => x.Id == copyId, ct);

        DocTypes.Gate gate = DocTypes.For(d.DocType);
        List<string> actions = [];
        bool writable = (await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouses, d.PrimaryWarehouseId, ct)).IsSuccess;
        if (writable)
        {
            if (d.Status == DocStatus.Draft && user.HasPermission(gate.Create))
            {
                actions.AddRange(["edit", "delete"]);
            }

            if (d.Status == DocStatus.Draft && user.HasPermission(gate.Submit))
            {
                actions.Add(twoStep ? "dispatch" : "submit");
            }

            if (d.Status is DocStatus.Submitted or DocStatus.InTransit && user.HasPermission(gate.Cancel))
            {
                actions.Add("cancel");
            }

            if (d.Status == DocStatus.Cancelled && copyId is null && user.HasPermission(gate.Create))
            {
                actions.Add("amend");
            }

            if (left.Values.Any(q => q > 0) && user.HasPermission(gate.Create))
            {
                actions.Add("return");
            }
        }

        if (d.Status == DocStatus.InTransit && user.HasPermission(InventoryPermissions.StockEntries.Receive) && d.TargetWarehouseId is { } target
            && (await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouses, target, ct)).IsSuccess)
        {
            actions.Add("receive");
        }

        bool prices = StockPrices.ShownOn(user, warehouses, d);
        Dictionary<Guid, string> serials = await SerialsAsync([.. lines.SelectMany(x => x.l.UnitIds ?? [])], ct);
        DocumentSummary summary = new(
            d.Id, d.Number, d.DocType.ToString(), d.Status.ToString(), d.PostingDate, d.SourceWarehouseId, d.TargetWarehouseId,
            d.ReceiptKind?.ToString(), d.SupplierId, d.IssueTo?.ToString(), d.FamilyId, d.IsReturn, d.ReturnAgainstId, d.AmendedFromId,
            lines.Count, prices ? lines.Sum(x => x.l.Amount) : null, d.CreatedByEmployeeId, d.CreatedAtUtc, d.SubmittedAtUtc, d.Reason);
        return new DocumentDetail(
            summary, d.BeneficiaryId, d.PurchaseOrderId, d.Reason, d.ShortfallReason, d.ReferenceNumber, d.Notes, d.CancelReason, twoStep,
            [.. lines.Select(x => new DocumentLine(
                x.l.Id, x.l.LineNo, x.l.ItemId, x.Code, x.NameAr, x.l.UomId, x.l.Qty, x.l.ConversionFactor, x.l.StockQty, x.StockUomId, prices ? x.l.Rate : null,
                prices ? x.l.ValuationRate : null, prices ? x.l.Amount : null, x.l.SystemQty, x.l.CountedQty, x.l.CountedQty is { } c && x.l.SystemQty is { } sq ? c - sq : null,
                x.l.ReceivedQty, x.l.ReceivedQty is { } r ? x.l.Qty - r : null, x.l.ReturnAgainstLineId, x.l.PurchaseOrderLineId,
                x.l.SerialNumbers, x.l.UnitIds, x.IsLendable, x.l.Notes, x.l.UpdateSupplierPrice)
            {
                LeftToReturn = left.TryGetValue(x.l.Id, out decimal rest) ? rest : null,
                UnitSerials = x.l.UnitIds is { Count: > 0 } ids ? [.. ids.Where(serials.ContainsKey).Select(id => serials[id])] : null,
            })],
            attachments, actions, version.ToString(System.Globalization.CultureInfo.InvariantCulture),
            await Needs.NeedChips.ForAsync(needs, user, lines.Select(x => x.l.NeedId), ct))
        {
            AmendedById = copySeen ? copyId : null,
        };
    }

#pragma warning disable AMS0002 // the devices the document itself names; the caller read the document through its warehouse scope
    private async Task<Dictionary<Guid, string>> SerialsAsync(Guid[] unitIds, CancellationToken ct) => unitIds.Length == 0
        ? []
        : await db.LendableUnits.AsNoTracking().Where(u => unitIds.Contains(u.Id) && u.SerialNumber != null).ToDictionaryAsync(u => u.Id, u => u.SerialNumber!, ct);
#pragma warning restore AMS0002
}

/// <summary>
/// <c>GET /{id}/preview</c> - the prototype's "effect on stock" panel: runs the planner on the draft and simulates the
/// moving average over today's balances (no lock, nothing written). Problems are the planner's first rule broken, or each
/// shortage by name. A finished document answers with what it did (its ledger rows).
/// </summary>
internal sealed class PreviewDocumentHandler(InventoryDbContext db, IWarehouseContext warehouses, ICurrentUser user) : IQueryHandler<PreviewDocumentQuery, DocumentPreview>
{
    public async Task<Result<DocumentPreview>> HandleAsync(PreviewDocumentQuery query, CancellationToken ct = default)
    {
        if (!DocTypes.TryParse(query.DocType, out DocType type))
        {
            return Result.Failure<DocumentPreview>(StockErrors.DocNotFound);
        }

        StockDocument? doc = await db.StockDocuments.AsNoTracking().ApplyWarehouseScope(warehouses)
            .FirstOrDefaultAsync(d => d.Id == query.Id && d.IsActive && d.DocType == type, ct);
        if (doc is null)
        {
            return Result.Failure<DocumentPreview>(StockErrors.DocNotFound);
        }

        List<StockDocumentItem> lines = await db.StockDocumentItems.AsNoTracking().Where(l => l.DocumentId == doc.Id).OrderBy(l => l.LineNo).ToListAsync(ct);
        if (doc.Status is DocStatus.Submitted or DocStatus.Cancelled)
        {
            // association_docs#237: a finished document shows what it did; a cancelled one gave everything back.
            IReadOnlyList<DocumentPreviewRow> did = doc.Status == DocStatus.Submitted ? await DocumentEffect.PostedAsync(db, doc, lines, ct) : [];
            return DocumentEffect.For(user, new DocumentPreview(false, did, [], type == DocType.StockAdjustment ? did.Sum(r => Math.Abs(r.ValueChange ?? 0)) : null, []));
        }

        return DocumentEffect.For(user, await DocumentEffect.PreviewAsync(db, doc, lines, ct));
    }
}

internal sealed class PreviewDraftValidator : AbstractValidator<PreviewDraftQuery>
{
    public PreviewDraftValidator()
    {
        RuleFor(q => q.DocType).Must(t => DocTypes.TryParse(t, out _)).WithMessage("نوع المستند غير صحيح.");
        DocumentInputRules.Header(this, q => q.Header);
        DocumentInputRules.Lines(this, q => q.DocType, q => q.Lines);
    }
}

/// <summary><c>POST /preview</c> (association_docs#238): what a document that is only typed would do. The lines are built and planned as the
/// submit does it, over today's balances; nothing is written and no number is taken. The gate is the one of creating it.</summary>
internal sealed class PreviewDraftHandler(
    InventoryDbContext db, IWarehouseContext warehouses, ICurrentUser user, TimeProvider time, ISupplierDirectory suppliers, IFamilyDirectory families) : IQueryHandler<PreviewDraftQuery, DocumentPreview>
{
    private readonly DocumentServices s = new(db, warehouses, user, time, suppliers, families);

    public async Task<Result<DocumentPreview>> HandleAsync(PreviewDraftQuery query, CancellationToken ct = default)
    {
        DocTypes.TryParse(query.DocType, out DocType type);
        Result<StockDocument> doc;
        if (query.ReturnAgainstId is { } originalId)
        {
            // association_docs#239: the return as «إنشاء مرتجع» makes it - its warehouse is the one of its original.
            StockDocument? original = await db.StockDocuments.AsNoTracking().ApplyWarehouseScope(warehouses)
                .FirstOrDefaultAsync(d => d.Id == originalId && d.IsActive && d.DocType == type, ct);
            doc = original is null ? StockErrors.DocNotFound : StockDocument.CreateReturn(original, string.Empty, null, s.Today);
        }
        else
        {
            DocumentHeaderInput h = query.Header;
            ReceiptKind? kind = Enum.TryParse(h.ReceiptKind, true, out ReceiptKind parsed) && Enum.IsDefined(parsed) ? parsed : null;
            doc = StockDocument.ToPlan(type, new StockDocument.Header(
                h.PostingDate, h.SourceWarehouseId, h.TargetWarehouseId, kind, null, null, null, null, null, null, null, null));
        }

        if (doc.IsFailure)
        {
            return Result.Failure<DocumentPreview>(doc.Error);
        }

        Result gate = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouses, doc.Value!.PrimaryWarehouseId, ct);
        if (gate.IsFailure)
        {
            return Result.Failure<DocumentPreview>(gate.Error);
        }

        if (type == DocType.StockTransfer && !await db.Warehouses.AnyAsync(w => w.Id == doc.Value.TargetWarehouseId, ct))
        {
            return Result.Failure<DocumentPreview>(WarehouseErrors.NotFound);
        }

        Result<List<StockDocumentItem>> lines = await DocumentRules.BuildLinesAsync(s, doc.Value, query.Lines ?? [], ct);
        return lines.IsFailure
            ? Result.Failure<DocumentPreview>(lines.Error)
            : DocumentEffect.For(user, await DocumentEffect.PreviewAsync(db, doc.Value, lines.Value!, ct));
    }
}

internal sealed class GetDocumentAttachmentFileHandler(InventoryDbContext db, IWarehouseContext warehouses, IFileStorage files)
    : IQueryHandler<GetDocumentAttachmentFileQuery, DocumentAttachmentFile>
{
    public async Task<Result<DocumentAttachmentFile>> HandleAsync(GetDocumentAttachmentFileQuery query, CancellationToken ct = default)
    {
        bool visible = DocTypes.TryParse(query.DocType, out DocType type)
            && await db.StockDocuments.ApplyWarehouseScope(warehouses).AnyAsync(d => d.Id == query.Id && d.IsActive && d.DocType == type, ct);
        Attachment? attachment = visible
            ? await db.Attachments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == query.AttachmentId && a.OwnerType == AttachmentOwnerType.StockDocument
                && a.OwnerId == query.Id && a.IsActive, ct)
            : null;
        if (attachment is null)
        {
            return Result.Failure<DocumentAttachmentFile>(StockErrors.DocNotFound);
        }

        string fullPath = files.ResolveFullPath(attachment.RelativePath);
        return File.Exists(fullPath)
            ? new DocumentAttachmentFile(fullPath, attachment.ContentType, attachment.OriginalName)
            : Result.Failure<DocumentAttachmentFile>(StockErrors.DocAttachmentNotFound);
    }
}
