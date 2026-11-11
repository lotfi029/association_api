using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web.Files;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.StockEntries;
using Inventory.Domain.Attachments;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.StockEntries;
using Inventory.Domain.Warehouses;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.StockEntries;

// INV2 S2b: receive, cancel, amend, attachments, and the warehouse's RequireReceiving flag (D2).

internal sealed class ReceiveStockEntryValidator : AbstractValidator<ReceiveStockEntryCommand>
{
    public ReceiveStockEntryValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Reason).MaximumLength(StockEntry.ReasonMaxLength); // review S2b P-4: old kitchen-return limit 500
        // INV-FIX-4/H4: no null item, an id each, no duplicate id, a non-negative quantity.
        RuleForEach(c => c.Items).NotNull().ChildRules(i =>
        {
            i.RuleFor(x => x.ItemId).NotEmpty();
            i.RuleFor(x => x.ReceivedQuantity).GreaterThanOrEqualTo(0).PrecisionScale(18, 3, true);
        }).When(c => c.Items is not null);
        RuleFor(c => c.Items).Must(items => items!.Where(i => i is not null).Select(i => i.ItemId).Distinct().Count() == items!.Count(i => i is not null))
            .WithMessage("لا يتكرر السطر في الاستلام.").When(c => c.Items is not null);
    }
}

/// <summary><c>POST stock-entries/{id}/receive</c>: an InTransit transfer or a system kitchen return. G5 on the receiving
/// warehouse with <c>StockEntries.Receive</c> (old ReceiveTransfer / ReceiveKitchenReturnReceipt).</summary>
internal sealed class ReceiveStockEntryHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider, ISupplierDirectory suppliers,
    IFamilyDirectory families, IKitchenDirectory kitchens, IKitchenRequestReader requests, IKitchenSeasonReader seasons)
    : ICommandHandler<ReceiveStockEntryCommand>
{
    public async Task<Result> HandleAsync(ReceiveStockEntryCommand command, CancellationToken ct = default)
    {
        StockEntryServices s = new(db, warehouseContext, currentUser, timeProvider, suppliers, families, kitchens, requests, seasons);
        await StockEntryMovements.LockAsync(db, command.Id, ct);
        StockEntry? entry = await db.StockEntries.FirstOrDefaultAsync(e => e.Id == command.Id && e.IsActive, ct);
        if (entry is null)
        {
            return Result.Failure(StockEntryErrors.NotFound);
        }

        // Review S2b D-1: an Issue has no target - scope (404) first, so an out-of-scope id never answers 409.
        if (entry.TargetWarehouseId is null)
        {
            Result visible = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, entry.SourceWarehouseId!.Value, ct);
            return visible.IsFailure ? visible : Result.Failure(StockEntryErrors.NotReceivable);
        }

        // The receiving warehouse (old ReceiveTransfer / ReceiveKitchenReturnReceipt G5 form).
        Result gate = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(
            db, warehouseContext, currentUser, entry.TargetWarehouseId.Value, InventoryPermissions.StockEntries.Receive, ct);
        if (gate.IsFailure)
        {
            return gate;
        }

        Result received = await StockEntryMovements.ReceiveAsync(
            s, entry, command.Items?.Select(i => (i.ItemId, i.ReceivedQuantity)).ToList(), command.Reason, ct);
        if (received.IsFailure)
        {
            return received;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class CancelStockEntryValidator : AbstractValidator<CancelStockEntryCommand>
{
    public CancelStockEntryValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب الإلغاء مطلوب.").MaximumLength(StockEntry.ReasonMaxLength);
    }
}

/// <summary><c>POST stock-entries/{id}/cancel</c>: lock, gate (<c>StockEntries.Cancel</c> on the moved warehouse), reverse.</summary>
internal sealed class CancelStockEntryHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider, ISupplierDirectory suppliers,
    IFamilyDirectory families, IKitchenDirectory kitchens, IKitchenRequestReader requests, IKitchenSeasonReader seasons)
    : ICommandHandler<CancelStockEntryCommand>
{
    public async Task<Result> HandleAsync(CancelStockEntryCommand command, CancellationToken ct = default)
    {
        StockEntryServices s = new(db, warehouseContext, currentUser, timeProvider, suppliers, families, kitchens, requests, seasons);
        await StockEntryMovements.LockAsync(db, command.Id, ct);
        StockEntry? entry = await db.StockEntries.FirstOrDefaultAsync(e => e.Id == command.Id && e.IsActive, ct);
        if (entry is null)
        {
            return Result.Failure(StockEntryErrors.NotFound);
        }

        Result gate = await StockEntryAccess.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, entry, InventoryPermissions.StockEntries.Cancel, ct);
        if (gate.IsFailure)
        {
            return gate;
        }

        Result cancelled = await StockEntryCanceller.CancelAsync(s, entry, command.Reason, ct);
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary><c>POST stock-entries/{id}/amend</c>: a Cancelled entry → a new Draft with the same header and the user's
/// lines (FEFO-chosen batches are not copied), numbered <c>&lt;original&gt;-&lt;n&gt;</c> where n counts every earlier
/// amendment of the original, active or not (review C-F11).</summary>
internal sealed class AmendStockEntryHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser)
    : ICommandHandler<AmendStockEntryCommand, StockEntryCreated>
{
    public async Task<Result<StockEntryCreated>> HandleAsync(AmendStockEntryCommand command, CancellationToken ct = default)
    {
        await StockEntryMovements.LockAsync(db, command.Id, ct);
        StockEntry? entry = await db.StockEntries.FirstOrDefaultAsync(e => e.Id == command.Id && e.IsActive, ct);
        if (entry is null)
        {
            return Result.Failure<StockEntryCreated>(StockEntryErrors.NotFound);
        }

        Result gate = await StockEntryAccess.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, entry, InventoryPermissions.StockEntries.Create, ct);
        if (gate.IsFailure)
        {
            return Result.Failure<StockEntryCreated>(gate.Error);
        }

        if (entry.Purpose == StockEntryPurpose.KitchenReturn || entry.Purpose == StockEntryPurpose.Loss && entry.SourceEntryId is not null)
        {
            return Result.Failure<StockEntryCreated>(StockEntryErrors.ReceiveOnly);
        }

        if (await db.StockEntries.AnyAsync(e => e.AmendedFromId == entry.Id && e.IsActive, ct))
        {
            return Result.Failure<StockEntryCreated>(StockEntryErrors.AlreadyAmended);
        }

        // The original of the chain: its number is the prefix every amendment shares.
        StockEntry root = entry;
        while (root.AmendedFromId is { } parentId)
        {
            StockEntry? parent = await db.StockEntries.AsNoTracking().FirstOrDefaultAsync(e => e.Id == parentId, ct);
            if (parent is null)
            {
                break;
            }

            root = parent;
        }

        string prefix = root.Number + "-";
        int earlier = await db.StockEntries.CountAsync(e => e.AmendedFromId != null && e.Number.StartsWith(prefix), ct);
        string number = prefix + (earlier + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

        Result<StockEntry> amended = entry.CreateAmendment(number, Guid.Parse(currentUser.UserId!));
        if (amended.IsFailure)
        {
            return Result.Failure<StockEntryCreated>(amended.Error);
        }

        StockEntry draft = amended.Value!;
        draft.StampSeason(entry.SeasonId);
        db.StockEntries.Add(draft);
        List<StockEntryItem> originals = await db.StockEntryItems.AsNoTracking().Where(i => i.EntryId == entry.Id).ToListAsync(ct);
        // A user line split by FEFO into several batch rows comes back as one line again.
        foreach (IGrouping<int, StockEntryItem> line in originals.GroupBy(i => i.LineNo).OrderBy(g => g.Key))
        {
            StockEntryItem first = line.First();
            // Review S2b P-1/D-3: a family-return line's batch is the user's choice (not an override) unless submit split it.
            // Z review: a manual batch choice survives only for a caller who may make one (else FEFO runs at submit).
            bool overrideKept = first.IsBatchOverridden && currentUser.HasPermission(InventoryPermissions.Batches.OverrideAllocation);
            bool keepBatch = overrideKept
                || entry.Purpose == StockEntryPurpose.FamilyReturn && entry.SourceEntryId is null && line.Count() == 1;
            Result<StockEntryItem> copy = StockEntryItem.Create(
                draft.Id, line.Key, first.ProductId, line.Sum(i => i.Quantity), keepBatch ? first.BatchId : null, overrideKept,
                first.BatchNumber, first.ExpiryDate, first.UnitValue, first.SerialNumbers, first.Notes, first.UnitOfMeasureId);
            if (copy.IsFailure)
            {
                return Result.Failure<StockEntryCreated>(copy.Error);
            }

            db.StockEntryItems.Add(copy.Value!);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success(new StockEntryCreated(draft.Id, draft.Number, draft.Status.ToString()));
    }
}

internal sealed class UploadStockEntryAttachmentValidator : AbstractValidator<UploadStockEntryAttachmentCommand>
{
    public UploadStockEntryAttachmentValidator()
    {
        RuleFor(c => c.EntryId).NotEmpty();
        RuleFor(c => c.Kind).Must(k => EnumInput.TryParseDefined(k, out AttachmentKind _)).WithMessage("نوع المرفق غير صحيح.");
        RuleFor(c => c.OriginalFileName).NotEmpty().MaximumLength(Attachment.OriginalNameMaxLength)
            .Must(n => StockEntryAttachments.AllowedExtensions.Contains(Path.GetExtension(n ?? string.Empty).ToLowerInvariant()))
            .WithMessage("يُقبل ملف بصيغة jpg أو jpeg أو png أو pdf فقط.");
        RuleFor(c => c.Content).NotEmpty();
    }
}

internal static class StockEntryAttachments
{
    public static readonly HashSet<string> AllowedExtensions = [".jpg", ".jpeg", ".png", ".pdf"];

    /// <summary>INV-FIX-1/H8: a proof counts at submit, so it changes only while Draft; nothing changes on a Cancelled entry.</summary>
    public static bool Allowed(StockEntry entry, AttachmentKind kind) =>
        entry.Status != StockEntryStatus.Cancelled && (kind != AttachmentKind.Proof || entry.Status == StockEntryStatus.Draft);
}

/// <summary><c>POST stock-entries/{id}/attachments</c> (<c>StockEntries.Attach</c>): the old proof upload (DistributionProof),
/// any entry, any kind. Magic bytes checked (RV2 X-L1); temp write committed only after the save returns.</summary>
internal sealed class UploadStockEntryAttachmentHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, IFileStorage fileStorage)
    : ICommandHandler<UploadStockEntryAttachmentCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(UploadStockEntryAttachmentCommand command, CancellationToken ct = default)
    {
        await StockEntryMovements.LockAsync(db, command.EntryId, ct);
        StockEntry? entry = await db.StockEntries.FirstOrDefaultAsync(e => e.Id == command.EntryId && e.IsActive, ct);
        if (entry is null)
        {
            return Result.Failure<Guid>(StockEntryErrors.NotFound);
        }

        Result gate = await StockEntryAccess.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, entry, InventoryPermissions.StockEntries.Attach, ct);
        if (gate.IsFailure)
        {
            return Result.Failure<Guid>(gate.Error);
        }

        EnumInput.TryParseDefined(command.Kind, out AttachmentKind kind);
        if (!StockEntryAttachments.Allowed(entry, kind))
        {
            return Result.Failure<Guid>(StockEntryErrors.AttachmentNotAllowed);
        }

        string extension = Path.GetExtension(command.OriginalFileName).ToLowerInvariant();
        if (!FileSignatures.Matches(extension, command.Content))
        {
            return Result.Failure<Guid>(StockEntryErrors.AttachmentContentMismatch);
        }

        // H8 shape: a new proof replaces the previous one (the old row is marked removed, never deleted - BR-007).
        if (kind == AttachmentKind.Proof)
        {
            foreach (Attachment previous in await db.Attachments.Where(a => a.OwnerType == AttachmentOwnerType.StockEntry && a.OwnerId == entry.Id
                         && a.Kind == AttachmentKind.Proof && a.IsActive).ToListAsync(ct))
            {
                previous.MarkRemoved();
            }
        }

        PendingFileWrite pending = await fileStorage.WriteTempAsync("Inventory", "StockEntry", entry.Id, extension, command.Content, ct);
        Result<Attachment> created = Attachment.Create(
            AttachmentOwnerType.StockEntry, entry.Id, kind, command.OriginalFileName, pending.RelativePath, FileSignatures.ContentTypeFor(extension),
            command.Content.LongLength, pending.Sha256, Guid.Parse(currentUser.UserId!));
        if (created.IsFailure)
        {
            await fileStorage.DeleteAsync(pending, ct);
            return Result.Failure<Guid>(created.Error);
        }

        db.Attachments.Add(created.Value!);
        bool saved = false;
        try
        {
            await db.SaveChangesAsync(ct);
            saved = true;
        }
        finally
        {
            if (saved)
            {
                fileStorage.Commit(pending);
            }
            else
            {
                await fileStorage.DeleteAsync(pending, ct);
            }
        }

        return Result.Success(created.Value!.Id);
    }
}

/// <summary><c>DELETE stock-entries/{id}/attachments/{attachmentId}</c>: metadata-only removal (BR-007: the file stays).</summary>
internal sealed class RemoveStockEntryAttachmentHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser)
    : ICommandHandler<RemoveStockEntryAttachmentCommand>
{
    public async Task<Result> HandleAsync(RemoveStockEntryAttachmentCommand command, CancellationToken ct = default)
    {
        await StockEntryMovements.LockAsync(db, command.EntryId, ct);
        StockEntry? entry = await db.StockEntries.FirstOrDefaultAsync(e => e.Id == command.EntryId && e.IsActive, ct);
        if (entry is null)
        {
            return Result.Failure(StockEntryErrors.NotFound);
        }

        Result gate = await StockEntryAccess.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, entry, InventoryPermissions.StockEntries.Attach, ct);
        if (gate.IsFailure)
        {
            return gate;
        }

        Attachment? attachment = await db.Attachments.FirstOrDefaultAsync(a => a.Id == command.AttachmentId && a.OwnerType == AttachmentOwnerType.StockEntry
            && a.OwnerId == entry.Id && a.IsActive, ct);
        if (attachment is null)
        {
            return Result.Failure(StockEntryErrors.AttachmentNotFound);
        }

        if (!StockEntryAttachments.Allowed(entry, attachment.Kind))
        {
            return Result.Failure(StockEntryErrors.AttachmentNotAllowed);
        }

        attachment.MarkRemoved();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>The file of an active attachment of an entry the caller can see (404 otherwise).</summary>
internal sealed class GetStockEntryAttachmentFileHandler(InventoryDbContext db, IWarehouseContext warehouseContext, IFileStorage fileStorage)
    : IQueryHandler<GetStockEntryAttachmentFileQuery, StockEntryAttachmentFile>
{
    public async Task<Result<StockEntryAttachmentFile>> HandleAsync(GetStockEntryAttachmentFileQuery query, CancellationToken ct = default)
    {
        bool visible = await db.StockEntries.ApplyWarehouseScope(warehouseContext).AnyAsync(e => e.Id == query.EntryId && e.IsActive, ct);
        if (!visible)
        {
            return Result.Failure<StockEntryAttachmentFile>(StockEntryErrors.NotFound);
        }

        Attachment? attachment = await db.Attachments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == query.AttachmentId
            && a.OwnerType == AttachmentOwnerType.StockEntry && a.OwnerId == query.EntryId && a.IsActive, ct);
        if (attachment is null)
        {
            return Result.Failure<StockEntryAttachmentFile>(StockEntryErrors.AttachmentNotFound);
        }

        string fullPath = fileStorage.ResolveFullPath(attachment.RelativePath);
        return File.Exists(fullPath)
            ? Result.Success(new StockEntryAttachmentFile(fullPath, attachment.ContentType, attachment.OriginalName))
            : Result.Failure<StockEntryAttachmentFile>(StockEntryErrors.AttachmentNotFound);
    }
}

/// <summary>D2: <c>PUT warehouses/{id}/require-receiving</c> (<c>Inventory.Warehouses.Update</c>, org-wide master data like the
/// rest of warehouse administration).</summary>
internal sealed class SetWarehouseRequireReceivingHandler(InventoryDbContext db) : ICommandHandler<SetWarehouseRequireReceivingCommand>
{
    public async Task<Result> HandleAsync(SetWarehouseRequireReceivingCommand command, CancellationToken ct = default)
    {
        Warehouse? warehouse = await db.Warehouses.FirstOrDefaultAsync(w => w.Id == command.WarehouseId, ct);
        if (warehouse is null)
        {
            return Result.Failure(WarehouseErrors.NotFound);
        }

        warehouse.SetRequireReceiving(command.RequireReceiving);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
