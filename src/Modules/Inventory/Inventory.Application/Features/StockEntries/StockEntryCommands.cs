using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.StockEntries;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.StockEntries;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Seasons;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.StockEntries;

internal sealed class CreateStockEntryValidator : AbstractValidator<CreateStockEntryCommand>
{
    public CreateStockEntryValidator() => StockEntryInput.Rules(this, c => c.Header, c => c.Lines, c => c.Lines);
}

internal sealed class UpdateStockEntryValidator : AbstractValidator<UpdateStockEntryCommand>
{
    public UpdateStockEntryValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        StockEntryInput.Rules(this, c => c.Header, c => c.Lines, c => c.Lines);
    }
}

/// <summary>Shared create/update work: the header checks, the season, the lines (written as a set, LineNo 1..n).</summary>
internal static class StockEntryDraft
{
    public static async Task<Result<StockEntryHeader>> PrepareHeaderAsync(StockEntryServices s, StockEntryHeaderInput input, CancellationToken ct)
    {
        Guid? kind = StockEntryInput.IsReceiptPurpose(input.Purpose) ? await StockEntryInput.GoodsKindAsync(s.Db, ct) : null;
        StockEntryHeader header = StockEntryInput.ToHeader(input, kind);
        Result shape = StockEntry.ValidateHeader(header);
        if (shape.IsFailure)
        {
            return Result.Failure<StockEntryHeader>(shape.Error);
        }

        // Review S2a P-4: a Loss links a transfer only when the system records a transit loss (S2b receive), never by hand.
        if (header.Purpose == StockEntryPurpose.Loss && header.SourceEntryId is not null)
        {
            return Result.Failure<StockEntryHeader>(StockEntryErrors.LinkNotAllowed);
        }

        if (header.PostingDate > OrganizationCalendar.Today(s.Time))
        {
            return Result.Failure<StockEntryHeader>(StockEntryErrors.DateInFuture);
        }

        if (kind is null && header.Purpose is StockEntryPurpose.Donation or StockEntryPurpose.Purchase)
        {
            return Result.Failure<StockEntryHeader>(StockEntryErrors.ContributionKindMissing);
        }

        Result rules = await StockEntryRules.CheckHeaderAsync(s, header, ct);
        return rules.IsFailure ? Result.Failure<StockEntryHeader>(rules.Error) : Result.Success(header);
    }

    /// <summary>SE-A1 (E3/N4): a receipt into a kitchen store, or a kitchen issue, carries the kitchen's Active season
    /// (required - the old receipt create refused without one).
    /// RVF (gap): a transfer INTO a kitchen store carries the store's Active season too (not required - an inactive store
    /// refuses the transfer anyway, WarehouseActiveRule).</summary>
    public static async Task<Result<Guid?>> SeasonAsync(StockEntryServices s, StockEntryHeader h, CancellationToken ct) =>
        h.EntryType == StockEntryType.Receipt && h.Purpose is StockEntryPurpose.Donation or StockEntryPurpose.Purchase
            ? await KitchenStoreSeason.ResolveAsync(s.Db, s.Seasons, h.TargetWarehouseId!.Value, null, required: true, ct)
            : h.EntryType == StockEntryType.Transfer && h.TargetWarehouseId is Guid target
                ? await KitchenStoreSeason.ResolveAsync(s.Db, s.Seasons, target, null, required: false, ct)
                : Result.Success<Guid?>(null);

    public static Result<List<StockEntryItem>> BuildItems(Guid entryId, StockEntryPurpose purpose, IReadOnlyList<StockEntryLineInput> lines) =>
        lines.Select((l, i) => StockEntryItem.Create(
            entryId, i + 1, l.ProductId, l.Quantity, l.BatchId, StockEntryRules.IsOverride(purpose, l.BatchId), l.BatchNumber, l.ExpiryDate,
            l.UnitValue, l.SerialNumbers, l.Notes, l.UnitOfMeasureId)).Collect();
}

/// <summary>INV2 §2.7 <c>POST stock-entries</c>: the header and every line in one request; D1 <c>submit: true</c> =
/// Save &amp; Submit (needs Submit on the same gate). Number: IN- receipt, OUT- issue, TRF- transfer.</summary>
internal sealed class CreateStockEntryHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider, ISupplierDirectory suppliers,
    IFamilyDirectory families, IKitchenDirectory kitchens, IKitchenRequestReader requests, IKitchenSeasonReader seasons)
    : ICommandHandler<CreateStockEntryCommand, StockEntryCreated>
{
    public async Task<Result<StockEntryCreated>> HandleAsync(CreateStockEntryCommand command, CancellationToken ct = default)
    {
        StockEntryServices s = new(db, warehouseContext, currentUser, timeProvider, suppliers, families, kitchens, requests, seasons);
        StockEntryHeader probe = StockEntryInput.ToHeader(command.Header, null);
        Result shape = StockEntry.ValidateHeader(probe);
        if (shape.IsFailure)
        {
            return Result.Failure<StockEntryCreated>(shape.Error);
        }

        // Route 403 → scope 404 (a non-kitchen purpose without its inventory permission is 403 first - see StockEntryAccess).
        Result gate = await StockEntryAccess.EnsureWarehouseWritableAsync(
            db, warehouseContext, currentUser, probe.EntryType, probe.Purpose, probe.SourceWarehouseId, probe.TargetWarehouseId,
            InventoryPermissions.StockEntries.Create, ct);
        if (gate.IsFailure)
        {
            return Result.Failure<StockEntryCreated>(gate.Error);
        }

        if (command.Submit)
        {
            Result submitGate = await StockEntryAccess.EnsureWarehouseWritableAsync(
                db, warehouseContext, currentUser, probe.EntryType, probe.Purpose, probe.SourceWarehouseId, probe.TargetWarehouseId,
                InventoryPermissions.StockEntries.Submit, ct);
            if (submitGate.IsFailure)
            {
                return Result.Failure<StockEntryCreated>(submitGate.Error.Status == StatusCodes403 ? StockEntryErrors.SubmitNotPermitted : submitGate.Error);
            }
        }

        if (probe.Purpose == StockEntryPurpose.KitchenReturn)
        {
            return Result.Failure<StockEntryCreated>(StockEntryErrors.ReceiveOnly);
        }

        Result<StockEntryHeader> header = await StockEntryDraft.PrepareHeaderAsync(s, command.Header, ct);
        if (header.IsFailure)
        {
            return Result.Failure<StockEntryCreated>(header.Error);
        }

        Result<Guid?> season = await StockEntryDraft.SeasonAsync(s, header.Value!, ct);
        if (season.IsFailure)
        {
            return Result.Failure<StockEntryCreated>(season.Error);
        }

        string number = await NextNumberAsync(db, header.Value!.EntryType, ct);
        Result<StockEntry> created = StockEntry.Create(number, header.Value!, s.EmployeeId);
        if (created.IsFailure)
        {
            return Result.Failure<StockEntryCreated>(created.Error);
        }

        StockEntry entry = created.Value!;
        entry.StampSeason(season.Value);
        Result<List<StockEntryItem>> items = StockEntryDraft.BuildItems(entry.Id, entry.Purpose, command.Lines);
        if (items.IsFailure)
        {
            return Result.Failure<StockEntryCreated>(items.Error);
        }

        Result lines = await StockEntryRules.CheckLinesAsync(s, entry, items.Value!, ct);
        if (lines.IsFailure)
        {
            return Result.Failure<StockEntryCreated>(lines.Error);
        }

        db.StockEntries.Add(entry);
        db.StockEntryItems.AddRange(items.Value!);
        await db.SaveChangesAsync(ct);

        if (command.Submit)
        {
            Result submitted = await StockEntrySubmitter.SubmitAsync(s, entry, items.Value!, ct);
            if (submitted.IsFailure)
            {
                return Result.Failure<StockEntryCreated>(submitted.Error);
            }

            await db.SaveChangesAsync(ct);
        }

        return Result.Success(new StockEntryCreated(entry.Id, entry.Number, entry.Status.ToString()));
    }

    private const int StatusCodes403 = 403;

    public static Task<string> NextNumberAsync(InventoryDbContext db, StockEntryType type, CancellationToken ct) => type switch
    {
        StockEntryType.Receipt => DocumentNumbering.NextAsync(db, DocumentNumbering.StockEntrySequences.In, "IN", 6, "-", ct),
        StockEntryType.Issue => DocumentNumbering.NextAsync(db, DocumentNumbering.StockEntrySequences.Out, "OUT", 6, "-", ct),
        _ => DocumentNumbering.NextAsync(db, DocumentNumbering.StockEntrySequences.Transfer, "TRF", 6, "-", ct),
    };
}

/// <summary><c>PUT stock-entries/{id}</c>: Draft only; replaces the header and the lines (the old lines are a Draft's,
/// removed outright - the BR-007 exception N6 recorded for a Draft receipt line).</summary>
internal sealed class UpdateStockEntryHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider, ISupplierDirectory suppliers,
    IFamilyDirectory families, IKitchenDirectory kitchens, IKitchenRequestReader requests, IKitchenSeasonReader seasons)
    : ICommandHandler<UpdateStockEntryCommand>
{
    public async Task<Result> HandleAsync(UpdateStockEntryCommand command, CancellationToken ct = default)
    {
        StockEntryServices s = new(db, warehouseContext, currentUser, timeProvider, suppliers, families, kitchens, requests, seasons);
        await StockEntryMovements.LockAsync(db, command.Id, ct); // RVF (INV2-S2b rule): the entry row first, like receive / cancel
        StockEntry? entry = await db.StockEntries.FirstOrDefaultAsync(e => e.Id == command.Id && e.IsActive, ct);
        if (entry is null)
        {
            return Result.Failure(StockEntryErrors.NotFound);
        }

        Result gate = await StockEntryAccess.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, entry, InventoryPermissions.StockEntries.Create, ct);
        if (gate.IsFailure)
        {
            return gate;
        }

        if (entry.Status != StockEntryStatus.Draft)
        {
            return Result.Failure(StockEntryErrors.NotDraft);
        }

        if (entry.Purpose == StockEntryPurpose.KitchenReturn)
        {
            return Result.Failure(StockEntryErrors.ReceiveOnly);
        }

        // The new header's own gate too (moving a Draft to another warehouse is itself scope-sensitive - N6).
        StockEntryHeader probe = StockEntryInput.ToHeader(command.Header, null);
        Result shape = StockEntry.ValidateHeader(probe);
        if (shape.IsFailure)
        {
            return shape;
        }

        // Review S2a P-5: a Draft never becomes a kitchen return; P-9/D-6: the type picks the number series (IN-/OUT-/TRF-),
        // so it can't change on an edit.
        if (probe.Purpose == StockEntryPurpose.KitchenReturn)
        {
            return Result.Failure(StockEntryErrors.ReceiveOnly);
        }

        if (probe.EntryType != entry.EntryType)
        {
            return Result.Failure(StockEntryErrors.TypeChangeNotAllowed);
        }

        Result newGate = await StockEntryAccess.EnsureWarehouseWritableAsync(
            db, warehouseContext, currentUser, probe.EntryType, probe.Purpose, probe.SourceWarehouseId, probe.TargetWarehouseId,
            InventoryPermissions.StockEntries.Create, ct);
        if (newGate.IsFailure)
        {
            return newGate;
        }

        Result<StockEntryHeader> header = await StockEntryDraft.PrepareHeaderAsync(s, command.Header, ct);
        if (header.IsFailure)
        {
            return Result.Failure(header.Error);
        }

        // Review S2a P-8 (old UpdateStockReceiptHeader): the season is re-resolved only when the receiving warehouse or the
        // purpose changes; otherwise the draft keeps its own.
        bool reseason = header.Value!.TargetWarehouseId != entry.TargetWarehouseId || header.Value!.Purpose != entry.Purpose;
        Result<Guid?> season = reseason ? await StockEntryDraft.SeasonAsync(s, header.Value!, ct) : Result.Success(entry.SeasonId);
        if (season.IsFailure)
        {
            return Result.Failure(season.Error);
        }

        Result replaced = entry.ReplaceHeader(header.Value!);
        if (replaced.IsFailure)
        {
            return replaced;
        }

        entry.StampSeason(season.Value);
        Result<List<StockEntryItem>> items = StockEntryDraft.BuildItems(entry.Id, entry.Purpose, command.Lines);
        if (items.IsFailure)
        {
            return Result.Failure(items.Error);
        }

        Result lines = await StockEntryRules.CheckLinesAsync(s, entry, items.Value!, ct);
        if (lines.IsFailure)
        {
            return lines;
        }

        db.StockEntryItems.RemoveRange(await db.StockEntryItems.Where(i => i.EntryId == entry.Id).ToListAsync(ct));
        db.StockEntryItems.AddRange(items.Value!);
        entry.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary><c>DELETE stock-entries/{id}</c>: a Draft only, soft (BR-007).</summary>
internal sealed class DeleteStockEntryHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser)
    : ICommandHandler<DeleteStockEntryCommand>
{
    public async Task<Result> HandleAsync(DeleteStockEntryCommand command, CancellationToken ct = default)
    {
        await StockEntryMovements.LockAsync(db, command.Id, ct); // RVF (INV2-S2b rule): the entry row first, like receive / cancel
        StockEntry? entry = await db.StockEntries.FirstOrDefaultAsync(e => e.Id == command.Id && e.IsActive, ct);
        if (entry is null)
        {
            return Result.Failure(StockEntryErrors.NotFound);
        }

        Result gate = await StockEntryAccess.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, entry, InventoryPermissions.StockEntries.Create, ct);
        if (gate.IsFailure)
        {
            return gate;
        }

        Result deleted = entry.Delete();
        if (deleted.IsFailure)
        {
            return deleted;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary><c>POST stock-entries/{id}/submit</c>.</summary>
internal sealed class SubmitStockEntryHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider, ISupplierDirectory suppliers,
    IFamilyDirectory families, IKitchenDirectory kitchens, IKitchenRequestReader requests, IKitchenSeasonReader seasons)
    : ICommandHandler<SubmitStockEntryCommand, StockEntryCreated>
{
    public async Task<Result<StockEntryCreated>> HandleAsync(SubmitStockEntryCommand command, CancellationToken ct = default)
    {
        StockEntryServices s = new(db, warehouseContext, currentUser, timeProvider, suppliers, families, kitchens, requests, seasons);
        await StockEntryMovements.LockAsync(db, command.Id, ct); // RVF (INV2-S2b rule): the entry row first, like receive / cancel
        StockEntry? entry = await db.StockEntries.FirstOrDefaultAsync(e => e.Id == command.Id && e.IsActive, ct);
        if (entry is null)
        {
            return Result.Failure<StockEntryCreated>(StockEntryErrors.NotFound);
        }

        Result gate = await StockEntryAccess.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, entry, InventoryPermissions.StockEntries.Submit, ct);
        if (gate.IsFailure)
        {
            return Result.Failure<StockEntryCreated>(gate.Error);
        }

        if (entry.Status != StockEntryStatus.Draft)
        {
            return Result.Failure<StockEntryCreated>(StockEntryErrors.NotDraft);
        }

        List<StockEntryItem> items = await db.StockEntryItems.Where(i => i.EntryId == entry.Id).ToListAsync(ct);
        Result submitted = await StockEntrySubmitter.SubmitAsync(s, entry, items, ct);
        if (submitted.IsFailure)
        {
            return Result.Failure<StockEntryCreated>(submitted.Error);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success(new StockEntryCreated(entry.Id, entry.Number, entry.Status.ToString()));
    }
}
