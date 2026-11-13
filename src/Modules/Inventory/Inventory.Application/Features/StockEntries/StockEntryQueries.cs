using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Allocation;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.StockEntries;
using Inventory.Domain.Attachments;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.StockEntries;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.StockEntries;

internal sealed class GetStockEntriesValidator : AbstractValidator<GetStockEntriesQuery>
{
    public GetStockEntriesValidator()
    {
        RuleFor(q => q.Page).GreaterThanOrEqualTo(1);
        RuleFor(q => q.PageSize).InclusiveBetween(1, 200);
        RuleFor(q => q.Type).Must(t => t is null || EnumInput.TryParseDefined(t, out StockEntryType _)).WithMessage("نوع الحركة غير صحيح.");
        RuleFor(q => q.Purpose).Must(p => p is null || EnumInput.TryParseDefined(p, out StockEntryPurpose _)).WithMessage("غرض الحركة غير صحيح.");
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined(s, out StockEntryStatus _)).WithMessage("حالة الحركة غير صحيحة.");
        RuleFor(q => q.Q).MaximumLength(100);
        RuleFor(q => q).Must(q => q.FromDate is null || q.ToDate is null || q.FromDate <= q.ToDate).WithMessage("تاريخ البداية بعد تاريخ النهاية.");
    }
}

/// <summary>INV2 §2.7 <c>GET stock-entries</c>: warehouse-scoped (source OR target), filtered, newest first, page of 20 by
/// default; each row carries its line count, total quantity and the party's name. <see cref="StockEntryPage.CountsByType"/>
/// counts the same filter across the three types (the list's type segment).</summary>
internal sealed class GetStockEntriesHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ISupplierDirectory suppliers, IFamilyDirectory families, IKitchenDirectory kitchens)
    : IQueryHandler<GetStockEntriesQuery, StockEntryPage>
{
    public async Task<Result<StockEntryPage>> HandleAsync(GetStockEntriesQuery q, CancellationToken ct = default)
    {
        IQueryable<StockEntry> query = db.StockEntries.AsNoTracking().ApplyWarehouseScope(warehouseContext).Where(e => e.IsActive);

        if (EnumInput.TryParseDefined(q.Purpose, out StockEntryPurpose purpose))
        {
            query = query.Where(e => e.Purpose == purpose);
        }

        if (EnumInput.TryParseDefined(q.Status, out StockEntryStatus status))
        {
            query = query.Where(e => e.Status == status);
        }

        if (q.WarehouseId is { } w)
        {
            query = query.Where(e => e.SourceWarehouseId == w || e.TargetWarehouseId == w);
        }

        if (q.SupplierId is { } sup)
        {
            query = query.Where(e => e.SupplierId == sup);
        }

        if (q.FamilyId is { } fam)
        {
            query = query.Where(e => e.FamilyId == fam);
        }

        if (q.KitchenId is { } kit)
        {
            query = query.Where(e => e.KitchenId == kit);
        }

        if (q.FromDate is { } from)
        {
            query = query.Where(e => e.PostingDate >= from);
        }

        if (q.ToDate is { } to)
        {
            query = query.Where(e => e.PostingDate <= to);
        }

        if (LikePattern.Contains(q.Q) is { } pattern)
        {
            // The number, or a party whose name matches (resolved through the directories - no cross-schema join).
            List<Guid> familyIds = [.. (await families.SearchAsync(q.Q, 50, activeOnly: false, ct)).Select(f => f.Id)];
            string needle = q.Q!.Trim();
            // Z review: every supplier type (donors and vendors) and kitchens - the list's party column shows all of them.
            List<Guid> supplierIds = [.. (await suppliers.ListDonorsAsync(ct)).Where(x => x.NameAr.Contains(needle, StringComparison.OrdinalIgnoreCase)).Select(x => x.Id)];
            IReadOnlyList<Guid> vendorIds = await suppliers.GetIdsByTypeAsync("Vendor", ct);
            if (vendorIds.Count > 0)
            {
                supplierIds.AddRange((await suppliers.GetAsync(vendorIds, ct)).Where(x => x.NameAr.Contains(needle, StringComparison.OrdinalIgnoreCase)).Select(x => x.Id));
            }

            List<Guid> kitchenIds = [.. (await kitchens.SearchAsync(q.Q, 50, activeOnly: false, ct)).Select(k => k.Id)];
            query = query.Where(e => EF.Functions.ILike(e.Number, pattern, LikePattern.EscapeChar)
                || e.FamilyId != null && familyIds.Contains(e.FamilyId.Value)
                || e.SupplierId != null && supplierIds.Contains(e.SupplierId.Value)
                || e.KitchenId != null && kitchenIds.Contains(e.KitchenId.Value));
        }

        var countsByType = (await query.GroupBy(e => e.EntryType).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct))
            .ToDictionary(x => x.Key.ToString(), x => x.Count);

        if (EnumInput.TryParseDefined(q.Type, out StockEntryType type))
        {
            query = query.Where(e => e.EntryType == type);
        }

        int total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(e => e.PostingDate).ThenByDescending(e => e.CreatedAtUtc).ThenByDescending(e => e.Id)
            .Skip((q.Page - 1) * q.PageSize).Take(q.PageSize)
            .Select(e => new
            {
                Entry = e,
                Lines = db.StockEntryItems.Where(i => i.EntryId == e.Id).Select(i => i.LineNo).Distinct().Count(),
                Quantity = db.StockEntryItems.Where(i => i.EntryId == e.Id).Sum(i => (decimal?)i.Quantity) ?? 0m,
            })
            .ToListAsync(ct);

        Dictionary<Guid, string> names = await PartyNamesAsync(rows.Select(r => r.Entry).ToList(), ct);
        List<StockEntrySummary> items = [.. rows.Select(r => new StockEntrySummary(
            r.Entry.Id, r.Entry.Number, r.Entry.EntryType.ToString(), r.Entry.Purpose.ToString(), r.Entry.Status.ToString(), r.Entry.PostingDate,
            r.Entry.SourceWarehouseId, r.Entry.TargetWarehouseId, r.Entry.SupplierId, r.Entry.FamilyId, r.Entry.KitchenId,
            PartyId(r.Entry) is { } pid && names.TryGetValue(pid, out string? name) ? name : null,
            r.Lines, r.Quantity, r.Entry.CreatedByEmployeeId, r.Entry.CreatedAtUtc))];
        return Result.Success(new StockEntryPage(items, total, countsByType));
    }

    public static Guid? PartyId(StockEntry e) => e.FamilyId ?? e.KitchenId ?? e.SupplierId;

    private async Task<Dictionary<Guid, string>> PartyNamesAsync(List<StockEntry> entries, CancellationToken ct)
    {
        Dictionary<Guid, string> names = [];
        Guid[] familyIds = [.. entries.Where(e => e.FamilyId != null).Select(e => e.FamilyId!.Value).Distinct()];
        Guid[] kitchenIds = [.. entries.Where(e => e.FamilyId == null && e.KitchenId != null).Select(e => e.KitchenId!.Value).Distinct()];
        Guid[] supplierIds = [.. entries.Where(e => e.FamilyId == null && e.KitchenId == null && e.SupplierId != null).Select(e => e.SupplierId!.Value).Distinct()];
        if (familyIds.Length > 0)
        {
            foreach (FamilyRef f in await families.GetAsync(familyIds, ct))
            {
                names[f.Id] = f.FullNameAr;
            }
        }

        if (kitchenIds.Length > 0)
        {
            foreach (KitchenRef k in await kitchens.GetAsync(kitchenIds, ct))
            {
                names[k.Id] = k.NameAr;
            }
        }

        if (supplierIds.Length > 0)
        {
            foreach (SupplierRef sup in await suppliers.GetAsync(supplierIds, ct))
            {
                names[sup.Id] = sup.NameAr;
            }
        }

        return names;
    }
}

/// <summary>INV2 §2.7 <c>GET stock-entries/{id}</c>: header, the user lines with their actual batch rows (one row per batch,
/// sharing <c>LineNo</c>), the ledger rows the entry wrote (reversals included), attachments and the actions the caller may
/// take now. Out of scope → 404.</summary>
internal sealed class GetStockEntryHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser)
    : IQueryHandler<GetStockEntryQuery, StockEntryDetail>
{
    public async Task<Result<StockEntryDetail>> HandleAsync(GetStockEntryQuery q, CancellationToken ct = default)
    {
        StockEntry? e = await db.StockEntries.AsNoTracking().ApplyWarehouseScope(warehouseContext).FirstOrDefaultAsync(x => x.Id == q.Id && x.IsActive, ct);
        if (e is null)
        {
            return Result.Failure<StockEntryDetail>(StockEntryErrors.NotFound);
        }

        bool targetIsKitchenStore = e.TargetWarehouseId is { } targetId
            && await db.Warehouses.AnyAsync(w => w.Id == targetId && w.KitchenId != null, ct);
        // Z review: the kitchen side acts only on a kitchen store (the count detail's S3 C-2 rule).
        Guid moved = StockEntryAccess.MovedWarehouse(e.EntryType, e.SourceWarehouseId, e.TargetWarehouseId);
        bool movedIsKitchenStore = await db.Warehouses.AnyAsync(w => w.Id == moved && w.KitchenId != null, ct);

        var items = await db.StockEntryItems.AsNoTracking().Where(i => i.EntryId == e.Id)
            .GroupJoin(db.ProductBatches, i => i.BatchId, b => b.Id, (i, b) => new { i, b })
            .SelectMany(x => x.b.DefaultIfEmpty(), (x, b) => new { x.i, BatchNumber = b != null ? b.BatchNumber : null, Expiry = b != null ? b.ExpiryDate : null })
            .ToListAsync(ct);
        // UOM: each line's own unit.
        Dictionary<Guid, (string NameAr, bool AllowsFractions)> units = await db.UnitsOfMeasure.AsNoTracking()
            .ToDictionaryAsync(u => u.Id, u => (u.NameAr, u.AllowsFractions), ct);
        List<StockEntryItemDetail> itemDetails = [.. items.OrderBy(x => x.i.LineNo).ThenBy(x => x.i.CreatedAtUtc).ThenBy(x => x.i.Id).Select(x => new StockEntryItemDetail(
            x.i.Id, x.i.LineNo, x.i.ProductId, x.i.Quantity, x.i.BatchId, x.BatchNumber ?? x.i.BatchNumber, x.Expiry ?? x.i.ExpiryDate, x.i.UnitValue,
            x.i.IsBatchOverridden, x.i.ReceivedQuantity, x.i.SerialNumbers, x.i.Notes, x.i.UnitOfMeasureId,
            x.i.UnitOfMeasureId is { } u && units.TryGetValue(u, out (string NameAr, bool AllowsFractions) unit) ? unit.NameAr : null,
            x.i.UnitOfMeasureId is { } f && units.TryGetValue(f, out (string NameAr, bool AllowsFractions) fu) ? fu.AllowsFractions : null))];

        List<StockEntryLedgerRow> ledger = await db.StockTransactions.AsNoTracking().ApplyWarehouseScope(warehouseContext)
            .Where(t => t.SourceDocumentType == StockEntrySubmitter.SourceDocumentType && t.SourceDocumentId == e.Id)
            .OrderBy(t => t.TransactionDate).ThenBy(t => t.Id)
            .Select(t => new StockEntryLedgerRow(t.Id, t.ProductId, t.WarehouseId, t.BatchId, t.Quantity, t.TransactionType.ToString(), t.TransactionDate, t.ReversalOfTransactionId))
            .ToListAsync(ct);

        List<StockEntryAttachment> attachments = await db.Attachments.AsNoTracking()
            .Where(a => a.OwnerType == AttachmentOwnerType.StockEntry && a.OwnerId == e.Id && a.IsActive)
            .OrderBy(a => a.CreatedAtUtc).ThenBy(a => a.Id)
            .Select(a => new StockEntryAttachment(a.Id, a.Kind.ToString(), a.OriginalName, a.ContentType, a.SizeBytes, a.UploadedByEmployeeId, a.CreatedAtUtc))
            .ToListAsync(ct);

        return Result.Success(new StockEntryDetail(
            e.Id, e.Number, e.EntryType.ToString(), e.Purpose.ToString(), e.Status.ToString(), e.PostingDate,
            e.SourceWarehouseId, e.TargetWarehouseId, e.SupplierId, e.FamilyId, e.BeneficiaryId, e.KitchenId, e.KitchenRequestId, e.PurchaseOrderId,
            e.ContributionKindId, e.SourceEntryId, e.ExternalRefType, e.ExternalRefId, e.ExternalRefNumber, e.AmendedFromId,
            e.StockSource?.ToString(), e.StockSourceSupplierId, e.Reason, e.ReferenceNumber, e.Notes, e.SeasonId,
            e.CreatedByEmployeeId, e.SubmittedByEmployeeId, e.SubmittedAtUtc, e.ReceivedOn, e.ReceivedByEmployeeId,
            e.CancelledByEmployeeId, e.CancelledAtUtc, e.CancelReason, itemDetails, ledger, attachments, AllowedActions(e, targetIsKitchenStore, movedIsKitchenStore)));
    }

    /// <summary>What the caller may do now, by state and permission (the warehouse gate decides at the call itself).</summary>
    private List<string> AllowedActions(StockEntry e, bool targetIsKitchenStore, bool movedIsKitchenStore)
    {
        List<string> actions = [];
        bool kitchenSide = movedIsKitchenStore && StockEntryAccess.KitchenSideAllowed(e.Purpose)
            && currentUser.HasPermission(Kitchen.Contracts.KitchenPermissions.Store.Operate);
        bool Can(string p) => kitchenSide
            || currentUser.HasPermission(p) && currentUser.HasPermission(StockEntryAccess.WriteOffPermission(e.Purpose, p));
        bool system = e.Purpose == StockEntryPurpose.KitchenReturn || e.Purpose == StockEntryPurpose.Loss && e.SourceEntryId is not null;
        switch (e.Status)
        {
            case StockEntryStatus.Draft when e.Purpose == StockEntryPurpose.KitchenReturn:
                if (Can(InventoryPermissions.StockEntries.Receive))
                {
                    actions.Add("Receive");
                }

                break;
            case StockEntryStatus.Draft:
                if (Can(InventoryPermissions.StockEntries.Create))
                {
                    actions.AddRange(["Edit", "Delete"]);
                }

                if (Can(InventoryPermissions.StockEntries.Submit))
                {
                    actions.Add("Submit");
                }

                break;
            case StockEntryStatus.InTransit:
                // Review S2b P-3: the receive gate is G5 on the target - a kitchen store's operator receives too.
                if (Can(InventoryPermissions.StockEntries.Receive)
                    || targetIsKitchenStore && currentUser.HasPermission(Kitchen.Contracts.KitchenPermissions.Store.Operate))
                {
                    actions.Add("Receive");
                }

                if (Can(InventoryPermissions.StockEntries.Cancel))
                {
                    actions.Add("Cancel");
                }

                break;
            case StockEntryStatus.Submitted:
                // S2b (P4): a kitchen issue, a received transfer, a kitchen return and an automatic loss are final.
                if (!system && e.Purpose is not (StockEntryPurpose.Kitchen or StockEntryPurpose.Transfer)
                    && Can(InventoryPermissions.StockEntries.Cancel))
                {
                    actions.Add("Cancel");
                }

                break;
            case StockEntryStatus.Cancelled:
                if (!system && Can(InventoryPermissions.StockEntries.Create))
                {
                    actions.Add("Amend");
                }

                break;
        }

        // Attachments: a proof while Draft, a signature or other file until cancelled (StockEntryAttachments.Allowed).
        if (e.Status != StockEntryStatus.Cancelled && Can(InventoryPermissions.StockEntries.Attach))
        {
            actions.Add("Attach");
        }

        actions.Add("Print");
        return actions;
    }
}

internal sealed class GetAllocationPreviewValidator : AbstractValidator<GetAllocationPreviewQuery>
{
    public GetAllocationPreviewValidator()
    {
        RuleFor(q => q.WarehouseId).NotEmpty();
        RuleFor(q => q.ProductId).NotEmpty();
        RuleFor(q => q.Quantity).GreaterThan(0);
        RuleFor(q => q.Purpose).Must(p => p is null || EnumInput.TryParseDefined(p, out StockEntryPurpose _)).WithMessage("غرض الحركة غير صحيح.");
        RuleFor(q => q.StockSource).Must(s => string.IsNullOrWhiteSpace(s) || EnumInput.TryParseDefined(s, out DistributionSource _)).WithMessage("مصدر المخزون غير صحيح.");
    }
}

/// <summary>INV2 §2.7 <c>GET stock-entries/allocation-preview</c>: the FEFO rows a quantity would draw now (the form's
/// "available / batch" column) - the same candidates and cut-off submit uses. Out-of-scope warehouse → 404.</summary>
internal sealed class GetAllocationPreviewHandler(InventoryDbContext db, IWarehouseContext warehouseContext, TimeProvider timeProvider)
    : IQueryHandler<GetAllocationPreviewQuery, AllocationPreview>
{
    public async Task<Result<AllocationPreview>> HandleAsync(GetAllocationPreviewQuery q, CancellationToken ct = default)
    {
        Result scope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, q.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<AllocationPreview>(scope.Error);
        }

        StockEntryPurpose purpose = EnumInput.TryParseDefined(q.Purpose, out StockEntryPurpose p) ? p : StockEntryPurpose.Family;
        DistributionSource? source = EnumInput.TryParseDefined(q.StockSource, out DistributionSource s) ? s : null;
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        DateOnly asOf = StockEntryAllocation.AsOf(purpose, today);

        // RVF: no unit given = the item's default unit, exactly what submit uses for a line without one (never every unit mixed).
        Guid? unitId = q.UnitOfMeasureId ?? await db.Products.AsNoTracking().Where(p => p.Id == q.ProductId).Select(p => p.UnitOfMeasureId).FirstOrDefaultAsync(ct);
        var rows = await db.Stock.AsNoTracking().ApplyWarehouseScope(warehouseContext)
            .Where(st => st.ProductId == q.ProductId && st.WarehouseId == q.WarehouseId && st.Quantity > 0)
            // UOM: a unit filter keeps FEFO inside that unit (submit groups by (product, unit) the same way).
            .Join(StockEntryAllocation.Candidates(db, purpose, purpose == StockEntryPurpose.Family ? source : null, q.StockSourceSupplierId, q.SupplierId)
                    .Where(b => unitId == null || b.UnitOfMeasureId == unitId), st => st.BatchId, b => b.Id,
                (st, b) => new { b.Id, b.BatchNumber, b.ExpiryDate, b.SupplierId, b.CreatedAtUtc, b.UnitOfMeasureId, st.Quantity })
            .ToListAsync(ct);

        AllocationResult allocation = BatchAllocator.Allocate(
            [.. rows.Select(r => new BatchAllocationCandidate(r.Id, r.ExpiryDate, DateOnly.FromDateTime(r.CreatedAtUtc), r.Quantity))], q.Quantity, asOf);
        var take = allocation.Lines.GroupBy(l => l.BatchId).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
        decimal available = rows.Where(r => r.ExpiryDate is null || r.ExpiryDate >= asOf).Sum(r => r.Quantity);
        return Result.Success(new AllocationPreview(
            available, allocation.ShortfallQuantity,
            [.. rows.Where(r => take.ContainsKey(r.Id)).OrderBy(r => r.ExpiryDate ?? DateOnly.MaxValue).ThenBy(r => r.CreatedAtUtc).ThenBy(r => r.Id)
                .Select(r => new AllocationPreviewRow(r.Id, r.BatchNumber, r.ExpiryDate, r.SupplierId, r.Quantity, take[r.Id], r.UnitOfMeasureId))]));
    }
}
