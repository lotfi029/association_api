using Beneficiaries.Contracts;
using BuildingBlocks;
using Inventory.Application.Features.Products;
using Inventory.Contracts;
using Inventory.Domain;
using Inventory.Domain.Batches;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Products;
using Inventory.Domain.StockEntries;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.StockEntries;

/// <summary>The services a stock entry's rules and submit need, built by each handler from its own injected services
/// (<c>AddModuleCqrs</c> registers handlers only).</summary>
internal sealed record StockEntryServices(
    InventoryDbContext Db, IWarehouseContext Warehouses, ICurrentUser User, TimeProvider Time, ISupplierDirectory Suppliers,
    IFamilyDirectory Families, IKitchenDirectory Kitchens, IKitchenRequestReader Requests, IKitchenSeasonReader Seasons)
{
    public Guid EmployeeId => Guid.Parse(User.UserId!);
}

/// <summary>
/// INV2 §2.2/§2.4: the header and line rules of every purpose, ported from the old documents' create / add-line /
/// confirm handlers (the fix ids kept beside each rule; checklist <c>docs/INV2-GATES.md</c>). Create, update and submit
/// all run them - submit re-checks every gate fresh, never trusting the draft (H9/C11).
/// </summary>
internal static class StockEntryRules
{
    /// <summary>The header's party, warehouse and link rules. <paramref name="atSubmit"/>: Z review (P4) - a few create-time
    /// checks the old confirms never re-ran are skipped at submit (a family return's family active; a Supplier stock
    /// source's supplier active - it must still exist).</summary>
    public static async Task<Result> CheckHeaderAsync(StockEntryServices s, StockEntryHeader h, CancellationToken ct, bool atSubmit = false)
    {
        InventoryDbContext db = s.Db;
        switch (h.Purpose)
        {
            case StockEntryPurpose.Donation or StockEntryPurpose.Purchase:
                {
                    // P4 (old CreateStockReceipt L22): a receipt names its supplier/donor - StockReceived carries a non-null
                    // SupplierId. Purchase ⇔ a Vendor supplier, Donation ⇔ any other type (so VendorReceiptConfirmed fires for
                    // exactly the Purchase receipts - plan §2.4).
                    if (h.SupplierId is not { } supplierId)
                    {
                        return Result.Failure(StockEntryErrors.SupplierRequired);
                    }

                    SupplierRef? supplier = (await s.Suppliers.GetAsync([supplierId], ct)).FirstOrDefault();
                    if (supplier is null)
                    {
                        return Result.Failure(StockEntryErrors.SupplierNotFound);
                    }

                    bool vendor = supplier.SupplierType == "Vendor";
                    if (h.Purpose == StockEntryPurpose.Purchase && !vendor)
                    {
                        return Result.Failure(StockEntryErrors.SupplierNotVendor);
                    }

                    if (h.Purpose == StockEntryPurpose.Donation && vendor)
                    {
                        return Result.Failure(StockEntryErrors.SupplierIsVendor);
                    }

                    // KS-A2 (P9) / FIX-1 (A7): a linked PO is the same warehouse and supplier, Sent or PartiallyReceived.
                    if (h.PurchaseOrderId is { } poId && !await PurchaseOrderMatchesAsync(s, poId, h.TargetWarehouseId!.Value, supplierId, ct))
                    {
                        return Result.Failure(StockEntryErrors.PurchaseOrderMismatch);
                    }

                    return Result.Success();
                }

            case StockEntryPurpose.Family when h.BeneficiaryId is { } personId
                && !(await s.Families.GetBeneficiariesByIdAsync([personId], ct)).Any(b => b.FamilyId == h.FamilyId):
            case StockEntryPurpose.FamilyReturn when h.BeneficiaryId is { } returnPersonId
                && !(await s.Families.GetBeneficiariesByIdAsync([returnPersonId], ct)).Any(b => b.FamilyId == h.FamilyId):
                // Review S4 K-3: the optional person is one of the family's own (S2a-10 recorded it unchecked).
                return Result.Failure(StockEntryErrors.BeneficiaryNotInFamily);

            case StockEntryPurpose.Family:
                {
                    // KS-A1 (S4): never from a kitchen store.
                    if (await db.Warehouses.AnyAsync(w => w.Id == h.SourceWarehouseId && w.KitchenId != null, ct))
                    {
                        return Result.Failure(StockEntryErrors.WarehouseIsKitchenStore);
                    }

                    Result family = await FamilyActiveAsync(s, h.FamilyId!.Value, ct);
                    if (family.IsFailure)
                    {
                        return family;
                    }

                    // DS-A (A7): a Supplier source names an active supplier (old CreateDistribution validator); the old confirm
                    // never re-read it, so submit only needs it to exist (Z review, P4).
                    if (h.StockSource == DistributionSource.Supplier
                        && !(atSubmit
                            ? (await s.Suppliers.GetAsync([h.StockSourceSupplierId!.Value], ct)).Count > 0
                            : await DistributionSourceRules.IsActiveSupplierAsync(s.Suppliers, h.StockSourceSupplierId!.Value, ct)))
                    {
                        return Result.Failure(StockEntryErrors.SupplierNotFound);
                    }

                    return Result.Success();
                }

            case StockEntryPurpose.Kitchen:
                return await KitchenIssueHeaderAsync(s, h, ct);

            case StockEntryPurpose.SupplierReturn:
                // Old CreateReturn (ToSupplier): the supplier exists (active is not checked - P4).
                return (await s.Suppliers.GetAsync([h.SupplierId!.Value], ct)).Count == 0
                    ? Result.Failure(StockEntryErrors.SupplierNotFound)
                    : Result.Success();

            case StockEntryPurpose.FamilyReturn:
                {
                    // Z review: a family's goods come back to a main warehouse, never a kitchen store (as a Family issue never
                    // leaves one) - kitchen roles read kitchen-store entries.
                    if (await db.Warehouses.AnyAsync(w => w.Id == h.TargetWarehouseId && w.KitchenId != null, ct))
                    {
                        return Result.Failure(StockEntryErrors.FamilyReturnToKitchenStore);
                    }

                    // Old CreateReturn checked the family; the old ConfirmReturn did not (Z review, P4).
                    if (!atSubmit)
                    {
                        Result family = await FamilyActiveAsync(s, h.FamilyId!.Value, ct);
                        if (family.IsFailure)
                        {
                            return family;
                        }
                    }

                    // D3 / old ValidateSourceDistributionAsync: a linked issue is a Submitted Issue/Family to the same family
                    // from the same warehouse (the return's target).
                    if (h.SourceEntryId is { } sourceId)
                    {
                        bool valid = await db.StockEntries.ApplyWarehouseScope(s.Warehouses).AnyAsync(e =>
                            e.Id == sourceId && e.EntryType == StockEntryType.Issue && e.Purpose == StockEntryPurpose.Family
                            && e.Status == StockEntryStatus.Submitted && e.FamilyId == h.FamilyId && e.SourceWarehouseId == h.TargetWarehouseId, ct);
                        if (!valid)
                        {
                            return Result.Failure(StockEntryErrors.SourceEntryInvalid);
                        }
                    }

                    return Result.Success();
                }

            default:
                // InternalUse / Loss (reason checked by the domain), Transfer (warehouses by the domain and the gate),
                // KitchenReturn (system-created).
                return Result.Success();
        }
    }

    /// <summary>The line rules (add-time in the old documents; re-run at submit).</summary>
    public static async Task<Result> CheckLinesAsync(StockEntryServices s, StockEntry entry, IReadOnlyList<StockEntryItem> items, CancellationToken ct, bool checkOverridePermission = true)
    {
        if (items.Count == 0)
        {
            return Result.Failure(StockEntryErrors.NoItems);
        }

        InventoryDbContext db = s.Db;
        Guid[] productIds = [.. items.Select(i => i.ProductId).Distinct()];
        Dictionary<Guid, Product> products = await db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        bool receiptIn = entry.Purpose is StockEntryPurpose.Donation or StockEntryPurpose.Purchase;

        // RVF: a receipt against a purchase order takes only the order's items (a line for another item was silently ignored
        // by the order's progress).
        if (entry.PurchaseOrderId is Guid poId)
        {
#pragma warning disable AMS0002 // the header check already matched this PO to the entry's (scoped) warehouse
            HashSet<Guid> onOrder = [.. await db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == poId).Select(l => l.ProductId).ToListAsync(ct)];
#pragma warning restore AMS0002
            if (productIds.Any(p => !onOrder.Contains(p)))
            {
                return Result.Failure(StockEntryErrors.ProductNotOnPurchaseOrder);
            }
        }

        Guid?[] namedBatchIds = [.. items.Where(i => i.BatchId is not null).Select(i => i.BatchId).Distinct()];
        // RVF-LOW (A6): every named batch and every unit a line can resolve to are read once here - no query per line.
        Dictionary<Guid, ProductBatch> namedBatches = await db.ProductBatches.Where(b => namedBatchIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, ct);
        var batchUnits = namedBatches.ToDictionary(b => b.Key, b => b.Value.UnitOfMeasureId);
        Guid?[] namedUnitIds = [.. items.Where(i => i.UnitOfMeasureId is not null).Select(i => i.UnitOfMeasureId).Distinct()];
        HashSet<Guid> activeUnits = [.. await db.UnitsOfMeasure.Where(u => namedUnitIds.Contains(u.Id) && u.IsActive).Select(u => u.Id).ToListAsync(ct)];
        Guid[] lineUnitIds = [.. namedUnitIds.Select(u => u!.Value)
            .Concat(products.Values.Where(p => p.UnitOfMeasureId is not null).Select(p => p.UnitOfMeasureId!.Value))
            .Concat(batchUnits.Values).Distinct()];
        HashSet<Guid> fractionUnits = [.. await db.UnitsOfMeasure.Where(u => lineUnitIds.Contains(u.Id) && u.AllowsFractions).Select(u => u.Id).ToListAsync(ct)];
        // UOM: these paths feed the Kitchen or a purchase order, which work in the product's default unit only.
        bool defaultUnitOnly = entry.PurchaseOrderId is not null || entry.Purpose is StockEntryPurpose.Kitchen or StockEntryPurpose.KitchenReturn;

        foreach (StockEntryItem item in items)
        {
            if (!products.TryGetValue(item.ProductId, out Product? product))
            {
                return Result.Failure(StockEntryErrors.ProductNotFound);
            }

            // UOM: the line's unit - the caller's, else a named batch's, else the product's default.
            Guid? named = item.BatchId is { } namedBatch && !receiptIn && batchUnits.TryGetValue(namedBatch, out Guid batchUnit) ? batchUnit : null;
            if (item.UnitOfMeasureId is { } given)
            {
                if (!activeUnits.Contains(given) && given != product.UnitOfMeasureId && given != named)
                {
                    return Result.Failure(StockEntryErrors.UnitNotFound);
                }
            }
            else if ((named ?? product.UnitOfMeasureId) is { } resolved)
            {
                item.SetUnit(resolved);
            }
            else
            {
                return Result.Failure(StockEntryErrors.UnitRequired);
            }

            Guid unitId = item.UnitOfMeasureId!.Value;
            if (named is { } batchOwnUnit && batchOwnUnit != unitId)
            {
                return Result.Failure(StockEntryErrors.BatchUnitMismatch);
            }

            if (defaultUnitOnly && product.UnitOfMeasureId is { } defaultUnit && unitId != defaultUnit)
            {
                return Result.Failure(StockEntryErrors.UnitMustBeDefault);
            }

            // FR-UOM-002 (RV3 INV-F5; INV-FIX-5/M8 for receipts): a unit without fractions takes whole numbers - the LINE's unit.
            if (!QuantityRules.IsAllowed(fractionUnits.Contains(unitId), item.Quantity))
            {
                return Result.Failure(StockEntryErrors.QuantityMustBeInteger);
            }

            if (receiptIn)
            {
                // LR (D5/D12): a lendable receipt line is whole, ≤ 500, one distinct serial per unit when given.
                Result lendable = LendableReceiptLines.Check(product, item.Quantity, item.SerialNumbers);
                if (lendable.IsFailure)
                {
                    return Result.Failure(lendable.Error);
                }

                if (product.IsBatchTracked)
                {
                    // INV-FIX-7/R12: the implicit batch's sentinel is never a real batch number.
                    if (item.BatchNumber == ProductBatch.UntrackedBatchNumber)
                    {
                        return Result.Failure(StockEntryErrors.ReservedBatchNumber);
                    }

                    // INV-FIX-7/R6: a tracked batch needs an expiry path (typed or the product's shelf life), whatever its
                    // number. The number itself is optional now - §2.5 generates B-<yyMMdd>-… at submit.
                    if (item.ExpiryDate is null && product.ShelfLifeDays is null)
                    {
                        return Result.Failure(StockEntryErrors.BatchNumberRequired);
                    }
                }

                continue;
            }

            // D12 / D-L13: lendable products are only lent (every Issue, Transfer and family return).
            if (product.IsLendable)
            {
                return Result.Failure(ProductErrors.IsLendable);
            }

            if (item.BatchId is not { } batchId)
            {
                continue;
            }

            if (!namedBatches.TryGetValue(batchId, out ProductBatch? batch) || batch.ProductId != item.ProductId)
            {
                return Result.Failure(StockEntryErrors.BatchNotFound);
            }

            switch (entry.Purpose)
            {
                case StockEntryPurpose.Family or StockEntryPurpose.Kitchen or StockEntryPurpose.Transfer:
                    // N7 / AddKitchenIssueItem: choosing a batch needs Inventory.Batches.OverrideAllocation.
                    // Review S2a P-7: add-time only, like the old AddDistributionItem / AddKitchenIssueItem (never re-checked at confirm).
                    if (checkOverridePermission && !s.User.HasPermission(InventoryPermissions.Batches.OverrideAllocation))
                    {
                        return Result.Failure(StockEntryErrors.OverrideAllocationNotPermitted);
                    }

                    // DS-A (A9): an overridden batch comes from the chosen source.
                    if (entry.Purpose == StockEntryPurpose.Family && entry.StockSource is { } source
                        && !DistributionSourceFilter.Matches(batch.SupplierId, source, entry.StockSourceSupplierId))
                    {
                        return Result.Failure(StockEntryErrors.OverrideBatchNotFromSource);
                    }

                    break;
                case StockEntryPurpose.SupplierReturn:
                    // INV-FIX-2/C5(a): a returned batch is that supplier's.
                    if (batch.SupplierId != entry.SupplierId)
                    {
                        return Result.Failure(StockEntryErrors.BatchNotFound);
                    }

                    break;
            }
        }

        return Result.Success();
    }

    /// <summary>INV2 §2.5 + P8: the batch a line names is an explicit choice. On a family return it is the issue's batch the
    /// goods go back into, not an override.</summary>
    public static bool IsOverride(StockEntryPurpose purpose, Guid? batchId) =>
        batchId is not null && purpose is not (StockEntryPurpose.FamilyReturn or StockEntryPurpose.Donation or StockEntryPurpose.Purchase or StockEntryPurpose.KitchenReturn);

    public static async Task<Result> FamilyActiveAsync(StockEntryServices s, Guid familyId, CancellationToken ct) =>
        await FamilyLinkGuard.CheckAsync(s.Db, s.Families, familyId, ct) switch
        {
            FamilyLinkState.NotFound => Result.Failure(StockEntryErrors.FamilyNotFound),
            FamilyLinkState.Inactive => Result.Failure(StockEntryErrors.FamilyInactive),
            _ => Result.Success(),
        };

    public static Task<bool> PurchaseOrderMatchesAsync(StockEntryServices s, Guid poId, Guid warehouseId, Guid supplierId, CancellationToken ct) =>
        s.Db.PurchaseOrders.ApplyWarehouseScope(s.Warehouses).AnyAsync(p =>
            p.Id == poId && p.WarehouseId == warehouseId && p.SupplierId == supplierId
            && (p.Status == PurchaseOrderStatus.Sent || p.Status == PurchaseOrderStatus.PartiallyReceived), ct);

    /// <summary>Old CreateKitchenIssue / ConfirmKitchenIssue #1, #4: the kitchen is active, the warehouse follows KS-A1 (S5),
    /// a named request is this kitchen's and open (Submitted / PartiallyIssued).</summary>
    public static async Task<Result> KitchenIssueHeaderAsync(StockEntryServices s, StockEntryHeader h, CancellationToken ct)
    {
        KitchenRef? kitchen = (await s.Kitchens.GetAsync([h.KitchenId!.Value], ct)).FirstOrDefault();
        if (kitchen is null)
        {
            return Result.Failure(StockEntryErrors.KitchenNotFound);
        }

        if (!kitchen.IsActive)
        {
            return Result.Failure(StockEntryErrors.KitchenInactive);
        }

        // KS-A1 (S5): a kitchen with at least one active store issues only from its own store(s); otherwise from a main
        // warehouse, never another kitchen's store.
        List<Guid> ownStores = await s.Db.Warehouses.Where(w => w.KitchenId == h.KitchenId && w.IsActive).Select(w => w.Id).ToListAsync(ct);
        bool allowed = ownStores.Count > 0
            ? ownStores.Contains(h.SourceWarehouseId!.Value)
            : await s.Db.Warehouses.AnyAsync(w => w.Id == h.SourceWarehouseId && w.KitchenId == null, ct);
        if (!allowed)
        {
            return Result.Failure(StockEntryErrors.WarehouseNotKitchenStore);
        }

        if (h.KitchenRequestId is { } requestId)
        {
            MaterialRequestSnapshot? request = (await s.Requests.GetAsync([requestId], ct)).FirstOrDefault();
            if (request is null)
            {
                return Result.Failure(StockEntryErrors.RequestNotFound);
            }

            if (request.KitchenId != h.KitchenId)
            {
                return Result.Failure(StockEntryErrors.RequestKitchenMismatch);
            }

            if (request.Status is not ("Submitted" or "PartiallyIssued"))
            {
                return Result.Failure(StockEntryErrors.RequestNotOpen);
            }
        }

        return Result.Success();
    }

    /// <summary>The old receipt's lendable codes, renamed to the entry's own (S6 retires Receipt.*).</summary>
}
