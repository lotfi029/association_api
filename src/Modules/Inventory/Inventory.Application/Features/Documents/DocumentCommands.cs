using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web.Files;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Documents;
using Inventory.Domain.Attachments;
using Inventory.Domain.Documents;
using Inventory.Domain.Errors;
using Inventory.Domain.Stock;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Seasons;
using Inventory.Infrastructure.Stock;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.Documents;

internal static class DocumentInputRules
{
    public static void Header<T>(AbstractValidator<T> v, Func<T, DocumentHeaderInput> header)
    {
        v.RuleFor(c => header(c)).NotNull();
        v.RuleFor(c => header(c).Reason).MaximumLength(500).When(c => header(c) is not null);
        v.RuleFor(c => header(c).ReferenceNumber).MaximumLength(100).When(c => header(c) is not null);
        v.RuleFor(c => header(c).Notes).MaximumLength(2000).When(c => header(c) is not null);
    }

    public static void Lines<T>(AbstractValidator<T> v, Func<T, IReadOnlyList<DocumentLineInput>?> lines)
    {
        v.RuleFor(c => lines(c)).Must(l => l is null || l.Count <= 500).WithMessage("خمسمئة سطر على الأكثر.");
        v.RuleFor(c => lines(c)).Must(l => l is null || l.All(x => x.Qty is >= 0 and <= 1_000_000_000 && x.Rate is null or >= 0 and <= 1_000_000_000
                && x.CountedQty is null or >= 0 and <= 1_000_000_000 && (x.SerialNumbers?.Count ?? 0) <= 1000 && (x.UnitIds?.Count ?? 0) <= 1000
                && (x.Notes?.Length ?? 0) <= 500 && (x.SerialNumbers?.All(n => n.Length <= 100) ?? true)))
            .WithMessage("قيمة سطر غير صالحة.");
    }
}

internal sealed class CreateDocumentValidator : AbstractValidator<CreateDocumentCommand>
{
    public CreateDocumentValidator()
    {
        RuleFor(c => c.DocType).Must(t => DocTypes.TryParse(t, out _)).WithMessage("نوع المستند غير صحيح.");
        DocumentInputRules.Header(this, c => c.Header);
        DocumentInputRules.Lines(this, c => c.Lines);
    }
}

/// <summary>Create a draft (WORKFLOWS §0): number reserved from the type's series (OB-2026-0001, …), the header checked
/// (warehouse scope 404 → shape → parties), the lines built with their frozen factors. A kitchen-store target stamps
/// the kitchen's active season (receipts and transfers into a store).</summary>
internal sealed class CreateDocumentHandler(InventoryDbContext db, IWarehouseContext warehouses, ICurrentUser user, TimeProvider time, ISupplierDirectory suppliers, IFamilyDirectory families, IKitchenSeasonReader seasons) : ICommandHandler<CreateDocumentCommand, DocumentCreated>
{
    private readonly DocumentServices s = new(db, warehouses, user, time, suppliers, families, seasons);

    public async Task<Result<DocumentCreated>> HandleAsync(CreateDocumentCommand command, CancellationToken ct = default)
    {
        DocTypes.TryParse(command.DocType, out DocType type);
        Result<StockDocument.Header> header = await DocumentRules.ParseHeaderAsync(s, type, command.Header, isReturn: false, ct);
        if (header.IsFailure)
        {
            return Result.Failure<DocumentCreated>(header.Error);
        }

        string number = await DocumentNumber.NextAsync(s, type, ct);
        Result<StockDocument> created = StockDocument.Create(type, number, header.Value!, s.EmployeeId);
        if (created.IsFailure)
        {
            return Result.Failure<DocumentCreated>(created.Error);
        }

        StockDocument doc = created.Value!;
        // AMS0002 (the F3 rule): the handler names its warehouse write gate itself, even though DocumentLoad already ran it.
        Result named = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(s.Db, s.Warehouses, doc.PrimaryWarehouseId, ct);
        if (named.IsFailure)
        {
            return Result.Failure<DocumentCreated>(StockErrors.DocNotFound);
        }

        s.Db.StockDocuments.Add(doc);
        Result season = await DocumentNumber.StampSeasonAsync(s, doc, ct);
        if (season.IsFailure)
        {
            return Result.Failure<DocumentCreated>(season.Error);
        }

        if (command.Lines is { Count: > 0 } inputs)
        {
            Result<List<StockDocumentItem>> lines = await DocumentRules.BuildLinesAsync(s, doc, inputs, ct);
            if (lines.IsFailure)
            {
                return Result.Failure<DocumentCreated>(lines.Error);
            }

            s.Db.StockDocumentItems.AddRange(lines.Value!);
        }

        await s.Db.SaveChangesAsync(ct);
        return new DocumentCreated(doc.Id, doc.Number, doc.Status.ToString());
    }
}

internal sealed class UpdateDocumentHeaderValidator : AbstractValidator<UpdateDocumentHeaderCommand>
{
    public UpdateDocumentHeaderValidator() => DocumentInputRules.Header(this, c => c.Header);
}

internal sealed class UpdateDocumentHeaderHandler(InventoryDbContext db, IWarehouseContext warehouses, ICurrentUser user, TimeProvider time, ISupplierDirectory suppliers, IFamilyDirectory families, IKitchenSeasonReader seasons) : ICommandHandler<UpdateDocumentHeaderCommand>
{
    private readonly DocumentServices s = new(db, warehouses, user, time, suppliers, families, seasons);

    public async Task<Result> HandleAsync(UpdateDocumentHeaderCommand command, CancellationToken ct = default)
    {
        if (!DocTypes.TryParse(command.DocType, out DocType type))
        {
            return StockErrors.DocNotFound;
        }

        Result<StockDocument> doc = await DocumentLoad.ForWriteAsync(s, type, command.Id, targetSide: false, ct);
        if (doc.IsFailure)
        {
            return doc.Error;
        }

        Result<StockDocument.Header> header = await DocumentRules.ParseHeaderAsync(s, type, command.Header, doc.Value!.IsReturn, ct);
        if (header.IsFailure)
        {
            return header.Error;
        }

        Result updated = doc.Value.UpdateHeader(header.Value!);
        if (updated.IsFailure)
        {
            return updated;
        }

        Result season = await DocumentNumber.StampSeasonAsync(s, doc.Value, ct);
        if (season.IsFailure)
        {
            return season;
        }

        await s.Db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ReplaceDocumentLinesValidator : AbstractValidator<ReplaceDocumentLinesCommand>
{
    public ReplaceDocumentLinesValidator() => DocumentInputRules.Lines(this, c => c.Lines);
}

/// <summary><c>PUT /{id}/lines</c>: replace all lines (draft only). The header is touched (xmin), so a submit that races
/// this edit fails with 409. BR-007 exception (recorded, like a draft receipt line): a draft's lines are hard-deleted -
/// nothing has moved yet.</summary>
internal sealed class ReplaceDocumentLinesHandler(InventoryDbContext db, IWarehouseContext warehouses, ICurrentUser user, TimeProvider time, ISupplierDirectory suppliers, IFamilyDirectory families, IKitchenSeasonReader seasons) : ICommandHandler<ReplaceDocumentLinesCommand>
{
    private readonly DocumentServices s = new(db, warehouses, user, time, suppliers, families, seasons);

    public async Task<Result> HandleAsync(ReplaceDocumentLinesCommand command, CancellationToken ct = default)
    {
        if (!DocTypes.TryParse(command.DocType, out DocType type))
        {
            return StockErrors.DocNotFound;
        }

        Result<StockDocument> doc = await DocumentLoad.ForWriteAsync(s, type, command.Id, targetSide: false, ct);
        if (doc.IsFailure)
        {
            return doc.Error;
        }

        if (doc.Value!.Status != DocStatus.Draft)
        {
            return StockErrors.DocNotDraft;
        }

        Result<List<StockDocumentItem>> lines = await DocumentRules.BuildLinesAsync(s, doc.Value, command.Lines, ct);
        if (lines.IsFailure)
        {
            return lines.Error;
        }

        await s.Db.StockDocumentItems.Where(l => l.DocumentId == doc.Value.Id).ExecuteDeleteAsync(ct);
        s.Db.StockDocumentItems.AddRange(lines.Value!);
        doc.Value.MarkLinesChanged();
        await s.Db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class DeleteDocumentHandler(InventoryDbContext db, IWarehouseContext warehouses, ICurrentUser user, TimeProvider time, ISupplierDirectory suppliers, IFamilyDirectory families, IKitchenSeasonReader seasons) : ICommandHandler<DeleteDocumentCommand>
{
    private readonly DocumentServices s = new(db, warehouses, user, time, suppliers, families, seasons);

    public async Task<Result> HandleAsync(DeleteDocumentCommand command, CancellationToken ct = default)
    {
        if (!DocTypes.TryParse(command.DocType, out DocType type))
        {
            return StockErrors.DocNotFound;
        }

        Result<StockDocument> doc = await DocumentLoad.ForWriteAsync(s, type, command.Id, targetSide: false, ct);
        if (doc.IsFailure)
        {
            return doc.Error;
        }

        Result deleted = doc.Value!.Delete();
        if (deleted.IsFailure)
        {
            return deleted;
        }

        await s.Db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SubmitDocumentHandler(InventoryDbContext db, IWarehouseContext warehouses, ICurrentUser user, TimeProvider time, ISupplierDirectory suppliers, IFamilyDirectory families, IKitchenSeasonReader seasons) : ICommandHandler<SubmitDocumentCommand, DocumentCreated>
{
    private readonly DocumentServices s = new(db, warehouses, user, time, suppliers, families, seasons);

    /// <summary>INV3-W AF-6: set only by the lending register (object initializer), never by the route - an OB the user makes
    /// keeps <c>OpeningBalance.ItemHasHistory</c>.</summary>
    internal bool AllowOpeningOverHistory { get; init; }

    public async Task<Result<DocumentCreated>> HandleAsync(SubmitDocumentCommand command, CancellationToken ct = default)
    {
        if (!DocTypes.TryParse(command.DocType, out DocType type))
        {
            return Result.Failure<DocumentCreated>(StockErrors.DocNotFound);
        }

        Result<StockDocument> doc = await DocumentLoad.ForWriteAsync(s, type, command.Id, targetSide: false, ct);
        if (doc.IsFailure)
        {
            return Result.Failure<DocumentCreated>(doc.Error);
        }

        if (doc.Value!.Status != DocStatus.Draft)
        {
            return Result.Failure<DocumentCreated>(StockErrors.DocNotDraft);
        }

        Result posted = await DocumentPosting.SubmitAsync(s, doc.Value, dispatch: false, ct, AllowOpeningOverHistory);
        if (posted.IsFailure)
        {
            return Result.Failure<DocumentCreated>(posted.Error);
        }

        await s.Db.SaveChangesAsync(ct);
        return new DocumentCreated(doc.Value.Id, doc.Value.Number, doc.Value.Status.ToString());
    }
}

internal sealed class DispatchTransferHandler(InventoryDbContext db, IWarehouseContext warehouses, ICurrentUser user, TimeProvider time, ISupplierDirectory suppliers, IFamilyDirectory families, IKitchenSeasonReader seasons) : ICommandHandler<DispatchTransferCommand, DocumentCreated>
{
    private readonly DocumentServices s = new(db, warehouses, user, time, suppliers, families, seasons);

    public async Task<Result<DocumentCreated>> HandleAsync(DispatchTransferCommand command, CancellationToken ct = default)
    {
        Result<StockDocument> doc = await DocumentLoad.ForWriteAsync(s, DocType.StockTransfer, command.Id, targetSide: false, ct);
        if (doc.IsFailure)
        {
            return Result.Failure<DocumentCreated>(doc.Error);
        }

        if (doc.Value!.Status != DocStatus.Draft)
        {
            return Result.Failure<DocumentCreated>(StockErrors.DocNotDraft);
        }

        Result posted = await DocumentPosting.SubmitAsync(s, doc.Value, dispatch: true, ct);
        if (posted.IsFailure)
        {
            return Result.Failure<DocumentCreated>(posted.Error);
        }

        await s.Db.SaveChangesAsync(ct);
        return new DocumentCreated(doc.Value.Id, doc.Value.Number, doc.Value.Status.ToString());
    }
}

internal sealed class ReceiveTransferValidator : AbstractValidator<ReceiveTransferCommand>
{
    public ReceiveTransferValidator()
    {
        RuleFor(c => c.ShortfallReason).MaximumLength(500);
        RuleFor(c => c.Lines).Must(l => l is null || l.Select(x => x.LineId).Distinct().Count() == l.Count).WithMessage("سطر مكرر.");
    }
}

/// <summary>Receive (two-step transfer): the gate is the TARGET warehouse (a keeper of the source only gets 404).</summary>
internal sealed class ReceiveTransferHandler(InventoryDbContext db, IWarehouseContext warehouses, ICurrentUser user, TimeProvider time, ISupplierDirectory suppliers, IFamilyDirectory families, IKitchenSeasonReader seasons) : ICommandHandler<ReceiveTransferCommand, DocumentCreated>
{
    private readonly DocumentServices s = new(db, warehouses, user, time, suppliers, families, seasons);

    public async Task<Result<DocumentCreated>> HandleAsync(ReceiveTransferCommand command, CancellationToken ct = default)
    {
        Result<StockDocument> doc = await DocumentLoad.ForWriteAsync(s, DocType.StockTransfer, command.Id, targetSide: true, ct);
        if (doc.IsFailure)
        {
            return Result.Failure<DocumentCreated>(doc.Error);
        }

        if (doc.Value!.Status != DocStatus.InTransit)
        {
            return Result.Failure<DocumentCreated>(StockErrors.DocNotInTransit);
        }

        Result posted = await DocumentPosting.ReceiveAsync(s, doc.Value, command.Lines, command.ShortfallReason, ct);
        if (posted.IsFailure)
        {
            return Result.Failure<DocumentCreated>(posted.Error);
        }

        await s.Db.SaveChangesAsync(ct);
        return new DocumentCreated(doc.Value.Id, doc.Value.Number, doc.Value.Status.ToString());
    }
}

internal sealed class CancelDocumentValidator : AbstractValidator<CancelDocumentCommand>
{
    public CancelDocumentValidator() => RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب الإلغاء مطلوب.").MaximumLength(500);
}

internal sealed class CancelDocumentHandler(InventoryDbContext db, IWarehouseContext warehouses, ICurrentUser user, TimeProvider time, ISupplierDirectory suppliers, IFamilyDirectory families, IKitchenSeasonReader seasons) : ICommandHandler<CancelDocumentCommand, DocumentCreated>
{
    private readonly DocumentServices s = new(db, warehouses, user, time, suppliers, families, seasons);

    public async Task<Result<DocumentCreated>> HandleAsync(CancelDocumentCommand command, CancellationToken ct = default)
    {
        if (!DocTypes.TryParse(command.DocType, out DocType type))
        {
            return Result.Failure<DocumentCreated>(StockErrors.DocNotFound);
        }

        Result<StockDocument> doc = await DocumentLoad.ForWriteAsync(s, type, command.Id, targetSide: false, ct);
        if (doc.IsFailure)
        {
            return Result.Failure<DocumentCreated>(doc.Error);
        }

        if (doc.Value!.Status is not (DocStatus.Submitted or DocStatus.InTransit))
        {
            return Result.Failure<DocumentCreated>(StockErrors.DocNotSubmitted);
        }

        Result cancelled = await DocumentPosting.CancelAsync(s, doc.Value, command.Reason, ct);
        if (cancelled.IsFailure)
        {
            return Result.Failure<DocumentCreated>(cancelled.Error);
        }

        await s.Db.SaveChangesAsync(ct);
        return new DocumentCreated(doc.Value.Id, doc.Value.Number, doc.Value.Status.ToString());
    }
}

/// <summary>Amend a cancelled document into a new draft <c>Number-n</c> (one live amendment - UX_Doc_Amend).</summary>
internal sealed class AmendDocumentHandler(InventoryDbContext db, IWarehouseContext warehouses, ICurrentUser user, TimeProvider time, ISupplierDirectory suppliers, IFamilyDirectory families, IKitchenSeasonReader seasons) : ICommandHandler<AmendDocumentCommand, DocumentCreated>
{
    private readonly DocumentServices s = new(db, warehouses, user, time, suppliers, families, seasons);

    public async Task<Result<DocumentCreated>> HandleAsync(AmendDocumentCommand command, CancellationToken ct = default)
    {
        if (!DocTypes.TryParse(command.DocType, out DocType type))
        {
            return Result.Failure<DocumentCreated>(StockErrors.DocNotFound);
        }

        Result<StockDocument> original = await DocumentLoad.ForWriteAsync(s, type, command.Id, targetSide: false, ct);
        if (original.IsFailure)
        {
            return Result.Failure<DocumentCreated>(original.Error);
        }

        // AMS0002 (the F3 rule): the handler names its warehouse write gate itself, even though DocumentLoad already ran it.
        Result named = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(s.Db, s.Warehouses, original.Value!.PrimaryWarehouseId, ct);
        if (named.IsFailure)
        {
            return Result.Failure<DocumentCreated>(StockErrors.DocNotFound);
        }

        if (await s.Db.StockDocuments.AnyAsync(d => d.AmendedFromId == command.Id && d.IsActive, ct))
        {
            return Result.Failure<DocumentCreated>(StockErrors.DocAlreadyAmended);
        }

        int n = await s.Db.StockDocuments.CountAsync(d => d.AmendedFromId == command.Id, ct) + 1;
        Result<StockDocument> draft = original.Value!.Amend($"{original.Value.Number}-{n}", s.EmployeeId, s.Today);
        if (draft.IsFailure)
        {
            return Result.Failure<DocumentCreated>(draft.Error);
        }

        s.Db.StockDocuments.Add(draft.Value!);
        List<StockDocumentItem> lines = await s.Db.StockDocumentItems.AsNoTracking().Where(l => l.DocumentId == command.Id).OrderBy(l => l.LineNo).ToListAsync(ct);
        foreach (StockDocumentItem line in lines)
        {
            Result<StockDocumentItem> copy = StockDocumentItem.Create(draft.Value!.Id, line.LineNo, new StockDocumentItem.Input(
                line.ItemId, line.UomId, line.Qty, line.ConversionFactor, line.Rate, line.SystemQty, line.CountedQty, line.ReturnAgainstLineId,
                line.PurchaseOrderLineId, line.SerialNumbers, line.UnitIds, line.Notes, line.UpdateSupplierPrice));
            if (copy.IsFailure)
            {
                return Result.Failure<DocumentCreated>(copy.Error);
            }

            s.Db.StockDocumentItems.Add(copy.Value!);
        }

        await s.Db.SaveChangesAsync(ct);
        return new DocumentCreated(draft.Value!.Id, draft.Value.Number, draft.Value.Status.ToString());
    }
}

/// <summary><c>POST /{id}/return</c> (PR, SI): a draft return against a submitted original; its lines are prefilled with
/// what is left on each original line (received / issued − already returned), in the stock unit.</summary>
internal sealed class CreateReturnHandler(InventoryDbContext db, IWarehouseContext warehouses, ICurrentUser user, TimeProvider time, ISupplierDirectory suppliers, IFamilyDirectory families, IKitchenSeasonReader seasons) : ICommandHandler<CreateReturnCommand, DocumentCreated>
{
    private readonly DocumentServices s = new(db, warehouses, user, time, suppliers, families, seasons);

    public async Task<Result<DocumentCreated>> HandleAsync(CreateReturnCommand command, CancellationToken ct = default)
    {
        if (!DocTypes.TryParse(command.DocType, out DocType type) || type is not (DocType.PurchaseReceipt or DocType.StockIssue))
        {
            return Result.Failure<DocumentCreated>(StockErrors.DocTypeMismatch);
        }

        Result<StockDocument> original = await DocumentLoad.ForWriteAsync(s, type, command.Id, targetSide: false, ct);
        if (original.IsFailure)
        {
            return Result.Failure<DocumentCreated>(original.Error);
        }

        // AMS0002 (the F3 rule): the handler names its warehouse write gate itself, even though DocumentLoad already ran it.
        Result named = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(s.Db, s.Warehouses, original.Value!.PrimaryWarehouseId, ct);
        if (named.IsFailure)
        {
            return Result.Failure<DocumentCreated>(StockErrors.DocNotFound);
        }

        string number = await DocumentNumber.NextAsync(s, type, ct);
        Result<StockDocument> draft = StockDocument.CreateReturn(original.Value!, number, s.EmployeeId, s.Today);
        if (draft.IsFailure)
        {
            return Result.Failure<DocumentCreated>(draft.Error);
        }

        s.Db.StockDocuments.Add(draft.Value!);
        List<StockDocumentItem> lines = await s.Db.StockDocumentItems.AsNoTracking().Where(l => l.DocumentId == command.Id).OrderBy(l => l.LineNo).ToListAsync(ct);
        Guid[] ids = [.. lines.Select(l => l.Id)];
        var returned = await s.Db.StockDocumentItems.AsNoTracking()
            .Where(l => l.ReturnAgainstLineId != null && ids.Contains(l.ReturnAgainstLineId.Value)
                && s.Db.StockDocuments.Any(d => d.Id == l.DocumentId && d.IsActive && d.Status == DocStatus.Submitted))
            .GroupBy(l => l.ReturnAgainstLineId!.Value).Select(g => new { g.Key, Qty = g.Sum(l => l.StockQty) }).ToListAsync(ct);
        Guid[] itemIds = [.. lines.Select(l => l.ItemId).Distinct()];
        Dictionary<Guid, Guid> stockUoms = await s.Db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.StockUomId, ct);
        int lineNo = 0;
        foreach (StockDocumentItem line in lines)
        {
            decimal left = line.StockQty - (returned.FirstOrDefault(r => r.Key == line.Id)?.Qty ?? 0);
            if (left <= 0)
            {
                continue;
            }

            Result<StockDocumentItem> copy = StockDocumentItem.Create(draft.Value!.Id, ++lineNo, new StockDocumentItem.Input(
                line.ItemId, stockUoms[line.ItemId], left, 1m, null, null, null, line.Id, null, null, null, null));
            if (copy.IsFailure)
            {
                return Result.Failure<DocumentCreated>(copy.Error);
            }

            s.Db.StockDocumentItems.Add(copy.Value!);
        }

        await s.Db.SaveChangesAsync(ct);
        return new DocumentCreated(draft.Value!.Id, draft.Value.Number, draft.Value.Status.ToString());
    }
}

/// <summary>SA <c>POST /{id}/load-lines</c>: every item with stock in the warehouse (or of a group, or the picked items),
/// one line each in the stock unit, with the balance as the system quantity snapshot (counted left empty).</summary>
internal sealed class LoadAdjustmentLinesHandler(InventoryDbContext db, IWarehouseContext warehouses, ICurrentUser user, TimeProvider time, ISupplierDirectory suppliers, IFamilyDirectory families, IKitchenSeasonReader seasons) : ICommandHandler<LoadAdjustmentLinesCommand, int>
{
    private const int MaxLoadedLines = 2000;

    private readonly DocumentServices s = new(db, warehouses, user, time, suppliers, families, seasons);

    public async Task<Result<int>> HandleAsync(LoadAdjustmentLinesCommand command, CancellationToken ct = default)
    {
        Result<StockDocument> doc = await DocumentLoad.ForWriteAsync(s, DocType.StockAdjustment, command.Id, targetSide: false, ct);
        if (doc.IsFailure)
        {
            return Result.Failure<int>(doc.Error);
        }

        if (doc.Value!.Status != DocStatus.Draft)
        {
            return Result.Failure<int>(StockErrors.DocNotDraft);
        }

        // AMS0002 (the F3 rule): the handler names its warehouse write gate itself, even though DocumentLoad already ran it.
        Result named = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(s.Db, s.Warehouses, doc.Value.PrimaryWarehouseId, ct);
        if (named.IsFailure)
        {
            return Result.Failure<int>(StockErrors.DocNotFound);
        }

        Guid warehouseId = doc.Value.TargetWarehouseId!.Value;
        IQueryable<Domain.Items.Item> items = s.Db.Items.AsNoTracking().Where(i => i.IsActive && !i.IsLendable);
        if (command.ItemIds is { Count: > 0 } picked)
        {
            items = items.Where(i => picked.Contains(i.Id));
        }
        else
        {
            items = items.Where(i => s.Db.StockBalances.Any(b => b.ItemId == i.Id && b.WarehouseId == warehouseId && b.ActualQty > 0));
            if (await Categories.CategoryTree.FilterIdsAsync(s.Db, command.GroupId, true, ct) is { } groups)
            {
                items = items.Where(i => groups.Contains(i.ItemGroupId));
            }
        }

        // KV2-RV (11): more than the cap is refused (narrow by group), never silently cut.
        var rows = await items.OrderBy(i => i.Code).Select(i => new { i.Id, i.StockUomId }).Take(MaxLoadedLines + 1).ToListAsync(ct);
        if (rows.Count > MaxLoadedLines)
        {
            return Result.Failure<int>(StockErrors.AdjustmentTooManyItems);
        }

        Dictionary<(Guid, Guid), MovingAverage.State> balances = await StockPoster.ReadAsync(s.Db, rows.Select(r => (r.Id, warehouseId)), ct);
        await s.Db.StockDocumentItems.Where(l => l.DocumentId == doc.Value.Id).ExecuteDeleteAsync(ct);
        int lineNo = 0;
        foreach (var row in rows)
        {
            Result<StockDocumentItem> line = StockDocumentItem.Create(doc.Value.Id, ++lineNo, new StockDocumentItem.Input(
                row.Id, row.StockUomId, 0, 1m, null, balances[(row.Id, warehouseId)].Qty, null, null, null, null, null, null));
            if (line.IsFailure)
            {
                return Result.Failure<int>(line.Error);
            }

            s.Db.StockDocumentItems.Add(line.Value!);
        }

        doc.Value.MarkLinesChanged();
        await s.Db.SaveChangesAsync(ct);
        return lineNo;
    }
}

internal sealed class UploadDocumentAttachmentValidator : AbstractValidator<UploadDocumentAttachmentCommand>
{
    public UploadDocumentAttachmentValidator()
    {
        RuleFor(c => c.Kind).Must(k => Enum.TryParse(k, true, out AttachmentKind kind) && Enum.IsDefined(kind)).WithMessage("نوع المرفق غير صحيح.");
        RuleFor(c => c.OriginalFileName).NotEmpty().MaximumLength(Attachment.OriginalNameMaxLength)
            .Must(n => DocumentNumber.AllowedExtensions.Contains(Path.GetExtension(n ?? string.Empty).ToLowerInvariant()))
            .WithMessage("يُقبل ملف بصيغة jpg أو jpeg أو png أو pdf فقط.");
        RuleFor(c => c.Content).NotEmpty();
    }
}

/// <summary>A proof / signature / photo file on a document: draft, or a signature on a submitted one. Magic bytes checked;
/// the temp write is committed only after the save returns. A new proof replaces the previous one (marked removed).</summary>
internal sealed class UploadDocumentAttachmentHandler(InventoryDbContext db, IWarehouseContext warehouses, ICurrentUser user, TimeProvider time, ISupplierDirectory suppliers, IFamilyDirectory families, IKitchenSeasonReader seasons, IFileStorage files) : ICommandHandler<UploadDocumentAttachmentCommand, Guid>
{
    private readonly DocumentServices s = new(db, warehouses, user, time, suppliers, families, seasons);

    public async Task<Result<Guid>> HandleAsync(UploadDocumentAttachmentCommand command, CancellationToken ct = default)
    {
        if (!DocTypes.TryParse(command.DocType, out DocType type))
        {
            return Result.Failure<Guid>(StockErrors.DocNotFound);
        }

        Result<StockDocument> doc = await DocumentLoad.ForWriteAsync(s, type, command.Id, targetSide: false, ct);
        if (doc.IsFailure)
        {
            return Result.Failure<Guid>(doc.Error);
        }

        Enum.TryParse(command.Kind, true, out AttachmentKind kind);
        if (!(doc.Value!.Status == DocStatus.Draft || doc.Value.Status == DocStatus.Submitted && kind == AttachmentKind.Signature))
        {
            return Result.Failure<Guid>(StockErrors.DocAttachmentNotAllowed);
        }

        string extension = Path.GetExtension(command.OriginalFileName).ToLowerInvariant();
        if (!FileSignatures.Matches(extension, command.Content))
        {
            return Result.Failure<Guid>(StockErrors.DocAttachmentContentMismatch);
        }

        if (kind == AttachmentKind.Proof)
        {
            foreach (Attachment previous in await s.Db.Attachments.Where(a => a.OwnerType == AttachmentOwnerType.StockDocument && a.OwnerId == doc.Value.Id
                         && a.Kind == AttachmentKind.Proof && a.IsActive).ToListAsync(ct))
            {
                previous.MarkRemoved();
            }
        }

        PendingFileWrite pending = await files.WriteTempAsync("Inventory", "StockDocument", doc.Value.Id, extension, command.Content, ct);
        Result<Attachment> created = Attachment.Create(
            AttachmentOwnerType.StockDocument, doc.Value.Id, kind, command.OriginalFileName, pending.RelativePath, FileSignatures.ContentTypeFor(extension),
            command.Content.LongLength, pending.Sha256, s.EmployeeId ?? Guid.Empty);
        if (created.IsFailure)
        {
            await files.DeleteAsync(pending, ct);
            return Result.Failure<Guid>(created.Error);
        }

        s.Db.Attachments.Add(created.Value!);
        bool saved = false;
        try
        {
            await s.Db.SaveChangesAsync(ct);
            saved = true;
        }
        finally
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

        return Result.Success(created.Value!.Id);
    }
}

/// <summary>Metadata-only removal (BR-007: the file stays) - draft documents only.</summary>
internal sealed class RemoveDocumentAttachmentHandler(InventoryDbContext db, IWarehouseContext warehouses, ICurrentUser user, TimeProvider time, ISupplierDirectory suppliers, IFamilyDirectory families, IKitchenSeasonReader seasons) : ICommandHandler<RemoveDocumentAttachmentCommand>
{
    private readonly DocumentServices s = new(db, warehouses, user, time, suppliers, families, seasons);

    public async Task<Result> HandleAsync(RemoveDocumentAttachmentCommand command, CancellationToken ct = default)
    {
        if (!DocTypes.TryParse(command.DocType, out DocType type))
        {
            return StockErrors.DocNotFound;
        }

        Result<StockDocument> doc = await DocumentLoad.ForWriteAsync(s, type, command.Id, targetSide: false, ct);
        if (doc.IsFailure)
        {
            return doc.Error;
        }

        if (doc.Value!.Status != DocStatus.Draft)
        {
            return StockErrors.DocAttachmentNotAllowed;
        }

        Attachment? attachment = await s.Db.Attachments.FirstOrDefaultAsync(a => a.Id == command.AttachmentId && a.OwnerType == AttachmentOwnerType.StockDocument
            && a.OwnerId == doc.Value.Id && a.IsActive, ct);
        if (attachment is null)
        {
            return StockErrors.DocAttachmentNotFound;
        }

        attachment.MarkRemoved();
        await s.Db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Numbering and the kitchen-store season stamp.</summary>
internal static class DocumentNumber
{
    public static readonly HashSet<string> AllowedExtensions = [".jpg", ".jpeg", ".png", ".pdf"];

    /// <summary>OB-2026-0001: the type's own sequence, the posting year of today.</summary>
    public static Task<string> NextAsync(DocumentServices s, DocType type, CancellationToken ct) =>
        DocumentNumbering.NextAsync(s.Db, DocTypes.Sequence(type), $"{DocTypes.Prefix(type)}-{s.Today.Year}", 4, "-", ct);

    /// <summary>A receipt or a transfer INTO a kitchen store carries the kitchen's active season (Finance's vendor draft
    /// reads it). KV2 (INV3 follow-up 6): a kitchen-contract document carries its season from the kitchen itself
    /// (`SetKitchenRef`); an Inventory user document into a store takes the Active one, and none is not an error.</summary>
    public static async Task<Result> StampSeasonAsync(DocumentServices s, StockDocument doc, CancellationToken ct)
    {
        if (doc.TargetWarehouseId is not { } target || doc.DocType is not (DocType.PurchaseReceipt or DocType.StockTransfer))
        {
            doc.StampSeason(null);
            return Result.Success();
        }

        Result<Guid?> season = await KitchenStoreSeason.ResolveAsync(s.Db, s.Seasons, target, null, required: false, ct);
        if (season.IsFailure)
        {
            return season.Error;
        }

        doc.StampSeason(season.Value);
        return Result.Success();
    }
}
