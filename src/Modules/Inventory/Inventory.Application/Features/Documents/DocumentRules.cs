using Beneficiaries.Contracts;
using BuildingBlocks;
using Inventory.Contracts;
using Inventory.Contracts.Documents;
using Inventory.Domain.Documents;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Items;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Items;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.Documents;

/// <summary>The services every document handler uses.</summary>
internal sealed record DocumentServices(
    InventoryDbContext Db, IWarehouseContext Warehouses, ICurrentUser User, TimeProvider Time, ISupplierDirectory Suppliers,
    IFamilyDirectory Families)
{
    public Guid? EmployeeId => Guid.TryParse(User.UserId, out Guid id) ? id : null;

    public DateTime NowUtc => Time.GetUtcNow().UtcDateTime;

    public DateOnly Today => OrganizationCalendar.Today(Time);
}

/// <summary>INV3: the document types, their route keys and their permissions (P0 mapping, owner-approved).</summary>
internal static class DocTypes
{
    public sealed record Gate(string View, string Create, string Submit, string Cancel, string Attach);

    public static readonly IReadOnlyDictionary<DocType, string> Routes = new Dictionary<DocType, string>
    {
        [DocType.OpeningBalance] = "opening-balances",
        [DocType.PurchaseReceipt] = "purchase-receipts",
        [DocType.StockIssue] = "stock-issues",
        [DocType.StockTransfer] = "stock-transfers",
        [DocType.StockAdjustment] = "stock-adjustments",
    };

    public static bool TryParse(string? value, out DocType type)
    {
        type = default;
        return value is not null && (Enum.TryParse(value, ignoreCase: true, out type) && Enum.IsDefined(type)
            || Routes.FirstOrDefault(r => r.Value == value) is { Value: not null } route && (type = route.Key) == route.Key);
    }

    /// <summary>OB: OpeningBalances.*; PR / SI / ST: StockEntries.*; SA: StockCounts.* (no Cancel of its own - Submit).</summary>
    public static Gate For(DocType type) => type switch
    {
        DocType.OpeningBalance => new(InventoryPermissions.OpeningBalances.View, InventoryPermissions.OpeningBalances.Create,
            InventoryPermissions.OpeningBalances.Submit, InventoryPermissions.OpeningBalances.Cancel, InventoryPermissions.OpeningBalances.Create),
        DocType.StockAdjustment => new(InventoryPermissions.StockCounts.View, InventoryPermissions.StockCounts.Create,
            InventoryPermissions.StockCounts.Submit, InventoryPermissions.StockCounts.Submit, InventoryPermissions.StockCounts.Create),
        _ => new(InventoryPermissions.StockEntries.View, InventoryPermissions.StockEntries.Create,
            InventoryPermissions.StockEntries.Submit, InventoryPermissions.StockEntries.Cancel, InventoryPermissions.StockEntries.Attach),
    };

    public static string Prefix(DocType type) => type switch
    {
        DocType.OpeningBalance => "OB",
        DocType.PurchaseReceipt => "PR",
        DocType.StockIssue => "SI",
        DocType.StockTransfer => "ST",
        _ => "SA",
    };

    public static string Sequence(DocType type) => $"doc_{Prefix(type).ToLowerInvariant()}_seq";
}

/// <summary>INV3 (WORKFLOWS §0): loading a document for a write - row lock first (the Kitchen R10 lesson: read after the
/// lock), then the warehouse write gate (404 out of scope).</summary>
internal static class DocumentLoad
{
    public static async Task<Result<StockDocument>> ForWriteAsync(DocumentServices s, DocType type, Guid id, bool targetSide, CancellationToken ct)
    {
        await s.Db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM inv."StockDocuments" WHERE "Id" = {id} FOR UPDATE""").ToListAsync(ct);
        StockDocument? doc = await s.Db.StockDocuments.FirstOrDefaultAsync(d => d.Id == id && d.IsActive && d.DocType == type, ct);
        if (doc is null)
        {
            return StockErrors.DocNotFound;
        }

        // INV3-W AF-8: under the row lock - a write made from an older version is refused (409), never applied over the newer.
        if (Infrastructure.Documents.DocumentWriteVersion.ExpectedFor(id) is { } expected
            && expected != s.Db.Entry(doc).Property<uint>("xmin").CurrentValue)
        {
            return StockErrors.DocStale;
        }

        Guid warehouseId = targetSide ? doc.TargetWarehouseId ?? doc.PrimaryWarehouseId : doc.PrimaryWarehouseId;
        Result gate = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(s.Db, s.Warehouses, warehouseId, ct);
        return gate.IsFailure ? StockErrors.DocNotFound : doc;
    }
}

/// <summary>INV3: the header rules that need other modules or the database (the domain checks the shape).</summary>
internal static class DocumentRules
{
    public static async Task<Result<StockDocument.Header>> ParseHeaderAsync(DocumentServices s, DocType type, DocumentHeaderInput h, bool isReturn, CancellationToken ct)
    {
        ReceiptKind? kind = null;
        IssueTo? issueTo = null;
        if (h.ReceiptKind is not null && !(Enum.TryParse(h.ReceiptKind, true, out ReceiptKind k) && Enum.IsDefined(k) && (kind = k) == k))
        {
            return Result.Failure<StockDocument.Header>(DomainErrors.ValueInvalid);
        }

        if (h.IssueTo is not null && !(Enum.TryParse(h.IssueTo, true, out IssueTo i) && Enum.IsDefined(i) && (issueTo = i) == i))
        {
            return Result.Failure<StockDocument.Header>(DomainErrors.ValueInvalid);
        }

        if (h.PostingDate > s.Today)
        {
            return Result.Failure<StockDocument.Header>(StockErrors.DocPostingDateInFuture);
        }

        StockDocument.Header header = new(
            h.PostingDate, h.SourceWarehouseId, h.TargetWarehouseId, kind, h.SupplierId, issueTo, h.FamilyId, h.BeneficiaryId,
            h.PurchaseOrderId, h.Reason?.Trim(), h.ReferenceNumber?.Trim(), h.Notes?.Trim());
        if (isReturn)
        {
            return header;
        }

        Result check = await CheckPartiesAsync(s, type, header, atSubmit: false, ct);
        return check.IsFailure ? Result.Failure<StockDocument.Header>(check.Error) : header;
    }

    /// <summary>
    /// Every warehouse the document names exists, is active and is writable by the caller (404 out of scope), then the
    /// party rules: a PR's supplier exists (active at create; exists at submit), Purchase ⇔ a vendor, a linked PO is open
    /// for the same warehouse and supplier; an SI to a family names an active family (never from a kitchen store) and a
    /// person of it.
    /// </summary>
    public static async Task<Result> CheckPartiesAsync(DocumentServices s, DocType type, StockDocument.Header h, bool atSubmit, CancellationToken ct)
    {
        InventoryDbContext db = s.Db;
        Guid? write = type is DocType.StockIssue or DocType.StockTransfer ? h.SourceWarehouseId : h.TargetWarehouseId;
        if (write is { } writable)
        {
            Result gate = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, s.Warehouses, writable, ct);
            if (gate.IsFailure)
            {
                return gate;
            }
        }

        if (type == DocType.StockTransfer && h.TargetWarehouseId is { } target && !await db.Warehouses.AnyAsync(w => w.Id == target, ct))
        {
            return Result.Failure(WarehouseErrors.NotFound);
        }

        Result active = await WarehouseActiveRule.EnsureActiveAsync(db, [h.SourceWarehouseId, h.TargetWarehouseId], ct);
        if (active.IsFailure)
        {
            return active;
        }

        switch (type)
        {
            case DocType.PurchaseReceipt when h.SupplierId is { } supplierId:
                {
                    SupplierRef? supplier = (await s.Suppliers.GetAsync([supplierId], ct)).FirstOrDefault();
                    if (supplier is null)
                    {
                        return Result.Failure(StockErrors.ReceiptSupplierNotFound);
                    }

                    if (!atSubmit && !supplier.IsActive)
                    {
                        return Result.Failure(StockErrors.ReceiptSupplierInactive);
                    }

                    // PNK D13: the type rules decide - a purchase needs the PO rule; a donation is refused only from a type
                    // the PO rule allows and the sponsorship rule doesn't.
                    bool vendor = supplier.Allows(SupplierFeatures.PurchaseOrderSupplier);
                    bool donor = supplier.Allows(SupplierFeatures.Sponsorship);
                    if (h.ReceiptKind == ReceiptKind.Purchase && !vendor)
                    {
                        return Result.Failure(StockErrors.ReceiptSupplierNotVendor);
                    }

                    if (h.ReceiptKind == ReceiptKind.Donation && vendor && !donor)
                    {
                        return Result.Failure(StockErrors.ReceiptSupplierIsVendor);
                    }

                    if (h.PurchaseOrderId is { } poId && !await db.PurchaseOrders.ApplyWarehouseScope(s.Warehouses).AnyAsync(p =>
                            p.Id == poId && p.WarehouseId == h.TargetWarehouseId && p.SupplierId == supplierId
                            && (p.Status == PurchaseOrderStatus.InProgress || p.Status == PurchaseOrderStatus.PartiallyReceived), ct))
                    {
                        return Result.Failure(StockErrors.ReceiptPurchaseOrderMismatch);
                    }

                    return Result.Success();
                }

            case DocType.StockIssue when h.IssueTo == IssueTo.Family && h.FamilyId is { } familyId:
                {
                    if (await db.Warehouses.AnyAsync(w => w.Id == h.SourceWarehouseId && w.IsKitchenStore, ct))
                    {
                        return Result.Failure(StockErrors.IssueFromKitchenStore);
                    }

                    Result family = await FamilyLinkGuard.CheckAsync(db, s.Families, familyId, ct) switch
                    {
                        FamilyLinkState.NotFound => Result.Failure(StockErrors.IssueFamilyNotFound),
                        FamilyLinkState.Inactive when !atSubmit => Result.Failure(StockErrors.IssueFamilyInactive),
                        _ => Result.Success(),
                    };
                    if (family.IsFailure)
                    {
                        return family;
                    }

                    if (h.BeneficiaryId is { } personId && !(await s.Families.GetBeneficiariesByIdAsync([personId], ct)).Any(b => b.FamilyId == familyId))
                    {
                        return Result.Failure(StockErrors.IssueBeneficiaryNotInFamily);
                    }

                    return Result.Success();
                }

            default:
                return Result.Success();
        }
    }

    /// <summary>
    /// Builds the lines from the input: the item exists (not a template - documents never carry one), the unit resolves
    /// to the item's stock unit through <see cref="UomResolver"/> (Uom.NoConversion) and its factor is frozen on the line.
    /// An SA line is in the stock unit and carries the balance as its system quantity. A lending line with no serial
    /// numbers is auto-numbered at submit.
    /// </summary>
    public static async Task<Result<List<StockDocumentItem>>> BuildLinesAsync(
        DocumentServices s, StockDocument doc, IReadOnlyList<DocumentLineInput> inputs, CancellationToken ct)
    {
        InventoryDbContext db = s.Db;
        Guid[] itemIds = [.. inputs.Select(l => l.ItemId).Distinct()];
        IReadOnlyDictionary<Guid, ItemConversionData> conversions = await ItemConversions.LoadManyAsync(db, itemIds, ct);
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).Select(i => new { i.Id }).ToDictionaryAsync(i => i.Id, ct);
        Dictionary<(Guid, Guid), Domain.Stock.MovingAverage.State> balances = doc.DocType == DocType.StockAdjustment
            ? await Infrastructure.Stock.StockPoster.ReadAsync(db, itemIds.Select(i => (i, doc.TargetWarehouseId!.Value)), ct)
            : [];

        List<StockDocumentItem> lines = [];
        int lineNo = 0;
        foreach (DocumentLineInput input in inputs)
        {
            if (!items.TryGetValue(input.ItemId, out var item) || !conversions.TryGetValue(input.ItemId, out ItemConversionData? data))
            {
                return Result.Failure<List<StockDocumentItem>>(ProductErrors.NotFound);
            }

            Guid uomId = doc.DocType == DocType.StockAdjustment ? data.StockUomId : input.UomId ?? data.StockUomId;
            Result<UomFactor> factor = data.Resolve(uomId);
            if (factor.IsFailure)
            {
                return Result.Failure<List<StockDocumentItem>>(factor.Error);
            }

            decimal? system = doc.DocType == DocType.StockAdjustment ? balances.GetValueOrDefault((input.ItemId, doc.TargetWarehouseId!.Value)).Qty : null;
            decimal qty = doc.DocType == DocType.StockAdjustment ? input.CountedQty ?? 0 : input.Qty;
            IReadOnlyList<string>? serials = input.AutoNumber ? null : input.SerialNumbers?.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).ToList();
            Result<StockDocumentItem> line = StockDocumentItem.Create(doc.Id, ++lineNo, new StockDocumentItem.Input(
                input.ItemId, uomId, qty, factor.Value.Factor, input.Rate, system, doc.DocType == DocType.StockAdjustment ? input.CountedQty : null,
                input.ReturnAgainstLineId, input.PurchaseOrderLineId, serials, input.UnitIds, input.Notes?.Trim(),
                doc.DocType == DocType.PurchaseReceipt && !doc.IsReturn && input.UpdatePrice));
            if (line.IsFailure)
            {
                return Result.Failure<List<StockDocumentItem>>(line.Error);
            }

            lines.Add(line.Value!);
        }

        return lines;
    }
}
