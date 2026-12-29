using System.Linq.Expressions;
using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Documents;

/// <summary>INV3 (ERD §5): the five documents.</summary>
internal enum DocType : byte
{
    OpeningBalance = 1,
    PurchaseReceipt = 2,
    StockIssue = 3,
    StockTransfer = 4,
    StockAdjustment = 5,
}

internal enum DocStatus : byte
{
    Draft = 1,
    Submitted = 2,
    InTransit = 3,
    Cancelled = 4,
}

internal enum ReceiptKind : byte
{
    Purchase = 1,
    Donation = 2,
}

internal enum IssueTo : byte
{
    Family = 1,
    Kitchen = 2,
    Internal = 3,

    /// <summary>SPN-R: goods a sponsorship pays for, issued to a sponsor (a donor supplier) receiving support - set only
    /// through <see cref="StockDocument.CreateForSponsor"/> (the user routes refuse it).</summary>
    Sponsor = 4,
}

/// <summary>KV2: what a production document points back to (the line and the external reference). Production without
/// kitchens: no kitchen, season or request.</summary>
internal sealed record KitchenReference(Guid? LineId, string ExternalRefType, Guid? ExternalRefId, string? ExternalRefNumber);

/// <summary>Production without kitchens: a production document is a kitchen issue, a document of a production line, or one
/// whose external reference type starts with «Kitchen» (every production writer uses such a type).</summary>
internal static class KitchenDocs
{
    /// <summary>Ready meals moved from production into an ordinary warehouse: an SA increase carrying the meal's cost per serving
    /// as its line rate (the only SA whose increase is valued at its own rate, not the current one).</summary>
    public const string MealsInRef = "KitchenMealsIn";

    /// <summary>Ready meals taken back from a warehouse to production: an SA decrease at the current rate.</summary>
    public const string MealsOutRef = "KitchenMealsOut";

    public static readonly Expression<Func<StockDocument, bool>> Is = d =>
        d.IssueTo == IssueTo.Kitchen || d.KitchenLineId != null || d.ExternalRefType != null && d.ExternalRefType.StartsWith("Kitchen");
}

/// <summary>
/// INV3 (ERD §5, WORKFLOWS §0): one header for OB / PR / SI / ST / SA. Draft → Submitted (→ Cancelled, reversal);
/// a two-step transfer goes Draft → InTransit (dispatch) → Submitted (receive). A cancelled document is amended into a
/// new draft numbered <c>Number-n</c>. The warehouse matrix (CK_Doc_Warehouses) is checked here and by the CHECK:
/// OB/PR/SA name the target, SI the source, ST both (different); a PR return uses the source, an SI return the target.
/// </summary>
internal sealed class StockDocument : Entity, IAuditable
{
    private StockDocument()
    {
    }

    public string Number { get; private set; } = null!;
    public DocType DocType { get; private set; }
    public DocStatus Status { get; private set; }
    public DateOnly PostingDate { get; private set; }
    public Guid? SourceWarehouseId { get; private set; }
    public Guid? TargetWarehouseId { get; private set; }
    public ReceiptKind? ReceiptKind { get; private set; }
    public Guid? SupplierId { get; private set; }
    public IssueTo? IssueTo { get; private set; }
    public Guid? FamilyId { get; private set; }
    public Guid? BeneficiaryId { get; private set; }
    public Guid? PurchaseOrderId { get; private set; }
    public bool IsReturn { get; private set; }
    public Guid? ReturnAgainstId { get; private set; }
    public Guid? AmendedFromId { get; private set; }
    public string? ExternalRefType { get; private set; }
    public Guid? ExternalRefId { get; private set; }
    public string? ExternalRefNumber { get; private set; }
    public string? Reason { get; private set; }
    public string? ShortfallReason { get; private set; }
    public string? ReferenceNumber { get; private set; }
    public string? Notes { get; private set; }

    /// <summary>KV2 (plan §C.1, V2): the kitchen production line a kitchen document serves (attribution, §12.3). Nullable,
    /// indexed; set only through <see cref="CreateForKitchen"/> / <see cref="SetKitchenRef"/>.</summary>
    public Guid? KitchenLineId { get; private set; }
    public string? CancelReason { get; private set; }
    public Guid? CreatedByEmployeeId { get; private set; }
    public Guid? SubmittedByEmployeeId { get; private set; }
    public DateTime? SubmittedAtUtc { get; private set; }
    public Guid? ReceivedByEmployeeId { get; private set; }
    public DateTime? ReceivedAtUtc { get; private set; }
    public Guid? CancelledByEmployeeId { get; private set; }
    public DateTime? CancelledAtUtc { get; private set; }

    /// <summary>The warehouse whose stock leaves (SI, ST, PR-return).</summary>
    public Guid? OutWarehouseId => DocType switch
    {
        DocType.StockIssue when !IsReturn => SourceWarehouseId,
        DocType.StockTransfer => SourceWarehouseId,
        DocType.PurchaseReceipt when IsReturn => SourceWarehouseId,
        _ => null,
    };

    /// <summary>The warehouse the document belongs to for scope (the source for SI / ST / PR-return).</summary>
    public Guid PrimaryWarehouseId => (SourceWarehouseId ?? TargetWarehouseId)!.Value;

    public record Header(
        DateOnly PostingDate, Guid? SourceWarehouseId, Guid? TargetWarehouseId, ReceiptKind? ReceiptKind, Guid? SupplierId,
        IssueTo? IssueTo, Guid? FamilyId, Guid? BeneficiaryId, Guid? PurchaseOrderId, string? Reason, string? ReferenceNumber, string? Notes);

    public static Result<StockDocument> Create(DocType type, string number, Header header, Guid? createdBy)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        StockDocument doc = new() { DocType = type, Number = number, Status = DocStatus.Draft, CreatedByEmployeeId = createdBy };
        Result set = doc.SetHeader(header, isReturn: false);
        return set.IsFailure ? set.Error : doc;
    }

    /// <summary>association_docs#238: a document that is only typed, to plan what it would do. It names what a plan reads - its warehouses
    /// and the kind of receipt - and is never saved.</summary>
    public static Result<StockDocument> ToPlan(DocType type, Header header)
    {
        Result<(Guid? Source, Guid? Target)> warehouses = WarehousesOf(type, header);
        return warehouses.IsFailure
            ? warehouses.Error
            : new StockDocument
            {
                DocType = type,
                Number = string.Empty,
                Status = DocStatus.Draft,
                PostingDate = header.PostingDate,
                SourceWarehouseId = warehouses.Value.Source,
                TargetWarehouseId = warehouses.Value.Target,
                ReceiptKind = type == DocType.PurchaseReceipt ? header.ReceiptKind : null,
            };
    }

    /// <summary>The warehouses a type names (CK_Doc_Warehouses): the one it needs and has not is refused, one it does not use is dropped.</summary>
    private static Result<(Guid? Source, Guid? Target)> WarehousesOf(DocType type, Header h)
    {
        bool needsSource = type is DocType.StockIssue or DocType.StockTransfer;
        bool needsTarget = type is DocType.OpeningBalance or DocType.PurchaseReceipt or DocType.StockTransfer or DocType.StockAdjustment;
        if (needsSource && h.SourceWarehouseId is null || needsTarget && h.TargetWarehouseId is null)
        {
            return StockErrors.DocWarehouseRequired;
        }

        if (type == DocType.StockTransfer && h.SourceWarehouseId == h.TargetWarehouseId)
        {
            return StockErrors.TransferSameWarehouse;
        }

        return (needsSource ? h.SourceWarehouseId : null, needsTarget ? h.TargetWarehouseId : null);
    }

    /// <summary>
    /// KV2 (V2, ADR-KV2-1): a document created by the kitchen contract (<c>IKitchenStockPosting</c>) only - the one path where
    /// <c>IssueTo = Kitchen</c> is allowed (the user routes keep <c>Issue.KitchenNotAvailable</c>). The header is validated as
    /// an Internal issue (source, reason), then switched to Kitchen, and the kitchen reference is stamped.
    /// </summary>
    public static Result<StockDocument> CreateForKitchen(DocType type, string number, Header header, KitchenReference reference, Guid? createdBy)
    {
        bool kitchenIssue = type == DocType.StockIssue;
        Header checkedHeader = kitchenIssue ? header with { IssueTo = Documents.IssueTo.Internal } : header;
        Result<StockDocument> created = Create(type, number, checkedHeader, createdBy);
        if (created.IsFailure)
        {
            return created;
        }

        StockDocument doc = created.Value!;
        if (kitchenIssue)
        {
            doc.IssueTo = Documents.IssueTo.Kitchen;
        }

        Result stamped = doc.SetKitchenRef(reference);
        return stamped.IsFailure ? stamped.Error : doc;
    }

    /// <summary>
    /// SPN-R: a sponsorship order's issue to a sponsor recipient - created only by the program inbox handler. The header is
    /// validated as an Internal issue (source, reason), then switched to Sponsor with the receiving supplier stamped.
    /// </summary>
    public static Result<StockDocument> CreateForSponsor(string number, Header header, Guid supplierId, Guid? createdBy)
    {
        if (supplierId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        Result<StockDocument> created = Create(DocType.StockIssue, number, header with { IssueTo = Documents.IssueTo.Internal, FamilyId = null, BeneficiaryId = null }, createdBy);
        if (created.IsFailure)
        {
            return created;
        }

        StockDocument doc = created.Value!;
        doc.IssueTo = Documents.IssueTo.Sponsor;
        doc.SupplierId = supplierId;
        return doc;
    }

    /// <summary>KV2 (V2): the reference on a production document - the line and the
    /// external reference (type / id / number) the kitchen and its reports read back.</summary>
    public Result SetKitchenRef(KitchenReference reference)
    {
        if (DomainErrors.Blank(reference.ExternalRefType))
        {
            return DomainErrors.IdRequired;
        }

        KitchenLineId = reference.LineId;
        ExternalRefType = reference.ExternalRefType;
        ExternalRefId = reference.ExternalRefId;
        ExternalRefNumber = reference.ExternalRefNumber;
        return Result.Success();
    }

    /// <summary>SE-3: the external reference of a document another module asked for (a program order's family issue - type
    /// <c>ProgramOrder</c>, the order group id, the order number). Kitchen documents use <see cref="SetKitchenRef"/>.</summary>
    public Result SetExternalRef(string type, Guid id, string? number)
    {
        if (DomainErrors.Blank(type) || id == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        ExternalRefType = type;
        ExternalRefId = id;
        ExternalRefNumber = number;
        return Result.Success();
    }

    /// <summary>A draft return of a submitted PR or SI (WORKFLOWS §7.1, §8.2): same party, the warehouse flipped.</summary>
    public static Result<StockDocument> CreateReturn(StockDocument original, string number, Guid? createdBy, DateOnly postingDate)
    {
        if (original.DocType is not (DocType.PurchaseReceipt or DocType.StockIssue) || original.IsReturn)
        {
            return StockErrors.DocTypeMismatch;
        }

        if (original.Status != DocStatus.Submitted)
        {
            return StockErrors.DocNotSubmitted;
        }

        return new StockDocument
        {
            DocType = original.DocType,
            Number = number,
            Status = DocStatus.Draft,
            PostingDate = postingDate,
            IsReturn = true,
            ReturnAgainstId = original.Id,
            SourceWarehouseId = original.DocType == DocType.PurchaseReceipt ? original.TargetWarehouseId : null,
            TargetWarehouseId = original.DocType == DocType.StockIssue ? original.SourceWarehouseId : null,
            SupplierId = original.SupplierId,
            FamilyId = original.FamilyId,
            BeneficiaryId = original.BeneficiaryId,
            CreatedByEmployeeId = createdBy,
        };
    }

    /// <summary>A copy of a cancelled document as a new draft, numbered <c>Number-n</c>.</summary>
    public Result<StockDocument> Amend(string number, Guid? createdBy, DateOnly postingDate)
    {
        if (Status != DocStatus.Cancelled)
        {
            return StockErrors.DocNotCancelled;
        }

        return new StockDocument
        {
            DocType = DocType,
            Number = number,
            Status = DocStatus.Draft,
            PostingDate = postingDate,
            SourceWarehouseId = SourceWarehouseId,
            TargetWarehouseId = TargetWarehouseId,
            ReceiptKind = ReceiptKind,
            SupplierId = SupplierId,
            IssueTo = IssueTo,
            FamilyId = FamilyId,
            BeneficiaryId = BeneficiaryId,
            PurchaseOrderId = PurchaseOrderId,
            IsReturn = IsReturn,
            ReturnAgainstId = ReturnAgainstId,
            AmendedFromId = Id,
            Reason = Reason,
            ReferenceNumber = ReferenceNumber,
            Notes = Notes,
            CreatedByEmployeeId = createdBy,
        };
    }

    public Result UpdateHeader(Header header)
    {
        if (Status != DocStatus.Draft)
        {
            return StockErrors.DocNotDraft;
        }

        return SetHeader(header, IsReturn);
    }

    private Result SetHeader(Header h, bool isReturn)
    {
        if (isReturn)
        {
            // A return keeps its party and warehouse direction; only the date, the reason and the notes change.
            PostingDate = h.PostingDate;
            Reason = h.Reason;
            ReferenceNumber = h.ReferenceNumber;
            Notes = h.Notes;
            if (DocType == DocType.PurchaseReceipt && h.SourceWarehouseId is { } source)
            {
                SourceWarehouseId = source;
            }

            if (DocType == DocType.StockIssue && h.TargetWarehouseId is { } target)
            {
                TargetWarehouseId = target;
            }

            return Result.Success();
        }

        Result<(Guid? Source, Guid? Target)> warehouses = WarehousesOf(DocType, h);
        if (warehouses.IsFailure)
        {
            return warehouses.Error;
        }

        if (DocType == DocType.PurchaseReceipt && (h.SupplierId is null || h.ReceiptKind is null))
        {
            return StockErrors.ReceiptSupplierRequired;
        }

        if (DocType == DocType.StockIssue)
        {
            switch (h.IssueTo)
            {
                case Documents.IssueTo.Family when h.FamilyId is null:
                    return StockErrors.IssueFamilyRequired;
                case Documents.IssueTo.Kitchen:
                    return StockErrors.IssueKitchenNotAvailable; // KV2 (V2): a kitchen issue is created only by the kitchen contract (CreateForKitchen)
                case Documents.IssueTo.Sponsor:
                    return StockErrors.IssueSponsorNotAvailable; // SPN-R: a sponsor issue is created only from a sponsorship order (CreateForSponsor)
                case Documents.IssueTo.Internal when DomainErrors.Blank(h.Reason):
                    return StockErrors.DocReasonRequired;
                case null:
                    return StockErrors.IssueFamilyRequired;
            }
        }

        if (DocType == DocType.StockAdjustment && DomainErrors.Blank(h.Reason))
        {
            return StockErrors.DocReasonRequired;
        }

        PostingDate = h.PostingDate;
        (SourceWarehouseId, TargetWarehouseId) = warehouses.Value;
        ReceiptKind = DocType == DocType.PurchaseReceipt ? h.ReceiptKind : null;
        SupplierId = DocType == DocType.PurchaseReceipt ? h.SupplierId : null;
        PurchaseOrderId = DocType == DocType.PurchaseReceipt ? h.PurchaseOrderId : null;
        IssueTo = DocType == DocType.StockIssue ? h.IssueTo : null;
        FamilyId = DocType == DocType.StockIssue && h.IssueTo == Documents.IssueTo.Family ? h.FamilyId : null;
        BeneficiaryId = FamilyId is null ? null : h.BeneficiaryId;
        Reason = h.Reason;
        ReferenceNumber = h.ReferenceNumber;
        Notes = h.Notes;
        return Result.Success();
    }

    /// <summary>A line edit touches the header (xmin), so a submit that races an edit fails with 409.</summary>
    public void MarkLinesChanged() => Touch();

    public Result Submit(Guid? employeeId, DateTime nowUtc)
    {
        if (Status != DocStatus.Draft)
        {
            return StockErrors.DocNotDraft;
        }

        Status = DocStatus.Submitted;
        SubmittedByEmployeeId = employeeId;
        SubmittedAtUtc = nowUtc;
        return Result.Success();
    }

    public Result Dispatch(Guid? employeeId, DateTime nowUtc)
    {
        if (DocType != DocType.StockTransfer)
        {
            return StockErrors.DocTypeMismatch;
        }

        if (Status != DocStatus.Draft)
        {
            return StockErrors.DocNotDraft;
        }

        Status = DocStatus.InTransit;
        SubmittedByEmployeeId = employeeId;
        SubmittedAtUtc = nowUtc;
        return Result.Success();
    }

    public Result Receive(Guid? employeeId, DateTime nowUtc, string? shortfallReason)
    {
        if (Status != DocStatus.InTransit)
        {
            return StockErrors.DocNotInTransit;
        }

        Status = DocStatus.Submitted;
        ReceivedByEmployeeId = employeeId;
        ReceivedAtUtc = nowUtc;
        ShortfallReason = shortfallReason;
        return Result.Success();
    }

    public Result Cancel(string reason, Guid? employeeId, DateTime nowUtc)
    {
        if (Status is not (DocStatus.Submitted or DocStatus.InTransit))
        {
            return StockErrors.DocNotSubmitted;
        }

        if (DomainErrors.Blank(reason))
        {
            return StockErrors.DocReasonRequired;
        }

        Status = DocStatus.Cancelled;
        CancelReason = reason.Trim();
        CancelledByEmployeeId = employeeId;
        CancelledAtUtc = nowUtc;
        return Result.Success();
    }

    /// <summary>Soft delete - drafts only; the number is kept and never reused.</summary>
    public Result Delete()
    {
        if (Status != DocStatus.Draft)
        {
            return StockErrors.DocNotDraft;
        }

        SetActive(false);
        return Result.Success();
    }

    /// <summary>The ledger voucher type of this document (the same numbers 1-5).</summary>
    public Stock.VoucherType VoucherType => (Stock.VoucherType)(byte)DocType;
}

/// <summary>
/// INV3 (ERD §5): one document line. <see cref="Qty"/> is in the line unit; <see cref="ConversionFactor"/> is frozen when
/// the line is saved and <see cref="StockQty"/> = Qty × factor (the stock unit). <see cref="Rate"/> is per line unit (OB/PR
/// input); <see cref="ValuationRate"/> per stock unit, the rate used at posting.
/// </summary>
internal sealed class StockDocumentItem : Entity
{
    private StockDocumentItem()
    {
    }

    public Guid DocumentId { get; private set; }
    public int LineNo { get; private set; }
    public Guid ItemId { get; private set; }
    public Guid UomId { get; private set; }
    public decimal Qty { get; private set; }
    public decimal ConversionFactor { get; private set; }
    public decimal StockQty { get; private set; }
    public decimal? Rate { get; private set; }
    public decimal? ValuationRate { get; private set; }
    public decimal? Amount { get; private set; }
    public decimal? SystemQty { get; private set; }
    public decimal? CountedQty { get; private set; }
    public decimal? ReceivedQty { get; private set; }
    public Guid? ReturnAgainstLineId { get; private set; }
    public Guid? PurchaseOrderLineId { get; private set; }
    public List<string>? SerialNumbers { get; private set; }
    public List<Guid>? UnitIds { get; private set; }
    public string? Notes { get; private set; }

    /// <summary>KPW (owner decision 2): a purchase receipt line's «تحديث سعر الصنف؟» - on submit the received price becomes the
    /// item's price for the receipt's supplier (<c>SupplierPricesReceived</c>). Never changes stock or money.</summary>
    public bool UpdateSupplierPrice { get; private set; }

    /// <summary>NWF (03-schema, D4): the family need this issue line supplies. Set only by <see cref="ForNeed"/> (the
    /// «تنفيذ» press) and carried over by <see cref="KeepNeeds"/> when a draft's lines are replaced; a bare Guid into Beneficiaries, no cross-schema FK.</summary>
    public Guid? NeedId { get; private set; }

    public record Input(
        Guid ItemId, Guid UomId, decimal Qty, decimal Factor, decimal? Rate, decimal? SystemQty, decimal? CountedQty,
        Guid? ReturnAgainstLineId, Guid? PurchaseOrderLineId, IReadOnlyList<string>? SerialNumbers, IReadOnlyList<Guid>? UnitIds, string? Notes, bool UpdateSupplierPrice = false);

    public static Result<StockDocumentItem> Create(Guid documentId, int lineNo, Input input)
    {
        if (documentId == Guid.Empty || input.ItemId == Guid.Empty || input.UomId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (input.Qty < 0 || input.Factor <= 0 || input.SystemQty < 0 || input.CountedQty < 0 || input.Rate < 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new StockDocumentItem
        {
            DocumentId = documentId,
            LineNo = lineNo,
            ItemId = input.ItemId,
            UomId = input.UomId,
            Qty = input.Qty,
            ConversionFactor = input.Factor,
            StockQty = Stock.MovingAverage.Round(input.Qty * input.Factor, Stock.MovingAverage.QtyScale),
            Rate = input.Rate,
            SystemQty = input.SystemQty,
            CountedQty = input.CountedQty,
            ReturnAgainstLineId = input.ReturnAgainstLineId,
            PurchaseOrderLineId = input.PurchaseOrderLineId,
            SerialNumbers = input.SerialNumbers is { Count: > 0 } s ? [.. s] : null,
            UnitIds = input.UnitIds is { Count: > 0 } u ? [.. u] : null,
            Notes = input.Notes,
            UpdateSupplierPrice = input.UpdateSupplierPrice,
        };
    }

    /// <summary>NWF (D23): one stock-issue line for one need - the need's item, quantity in the stock unit.</summary>
    public static Result<StockDocumentItem> ForNeed(Guid documentId, int lineNo, Guid needId, Guid itemId, Guid stockUomId, decimal qty)
    {
        if (needId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (qty <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        Result<StockDocumentItem> created = Create(documentId, lineNo, new Input(itemId, stockUomId, qty, 1m, null, null, null, null, null, null, null, null));
        if (created.IsFailure)
        {
            return created;
        }

        created.Value!.NeedId = needId;
        return created;
    }

    /// <summary>Replacing the lines of a Draft made from needs: the items and stock quantities must stay as they are (the unit,
    /// the serials, the notes and the order may change), and each need stays on the line that supplies it - losing the link
    /// would leave the need open to a second issue. A document with no need changes freely.</summary>
    public static Result KeepNeeds(IReadOnlyList<StockDocumentItem> replaced, IReadOnlyList<StockDocumentItem> lines)
    {
        if (replaced.All(l => l.NeedId is null))
        {
            return Result.Success();
        }

        if (replaced.Count != lines.Count)
        {
            return Result.Failure(NeedPressErrors.DocumentLocked);
        }

        List<StockDocumentItem> left = [.. replaced.OrderBy(l => l.LineNo)];
        foreach (StockDocumentItem line in lines)
        {
            StockDocumentItem? source = left.FirstOrDefault(l => l.ItemId == line.ItemId && l.StockQty == line.StockQty);
            if (source is null)
            {
                return Result.Failure(NeedPressErrors.DocumentLocked);
            }

            line.NeedId = source.NeedId;
            left.Remove(source);
        }

        return Result.Success();
    }

    /// <summary>association_docs#249: a person who is not shown the prices of a draft replaces its lines. A line that comes back without
    /// a price keeps the one its item had, per the line's own unit, so the save never wipes what the person could not see.</summary>
    public static void KeepRates(IReadOnlyList<StockDocumentItem> replaced, IReadOnlyList<StockDocumentItem> lines)
    {
        List<StockDocumentItem> left = [.. replaced.Where(l => l.Rate is not null).OrderBy(l => l.LineNo)];
        foreach (StockDocumentItem line in lines.Where(l => l.Rate is null))
        {
            StockDocumentItem? source = left.FirstOrDefault(l => l.ItemId == line.ItemId && l.UomId == line.UomId)
                ?? left.FirstOrDefault(l => l.ItemId == line.ItemId);
            if (source is null)
            {
                continue;
            }

            line.Rate = source.UomId == line.UomId
                ? source.Rate
                : Stock.MovingAverage.Round(source.Rate!.Value / source.ConversionFactor * line.ConversionFactor, Stock.MovingAverage.RateScale);
            left.Remove(source);
        }
    }

    /// <summary>The rate and amount used at posting (per stock unit; amount = stock qty × rate).</summary>
    public void SetValuation(decimal valuationRate, decimal amount)
    {
        ValuationRate = valuationRate;
        Amount = amount;
    }

    /// <summary>An adjustment's re-read system quantity (the difference is counted − system).</summary>
    public void SetSystemQty(decimal systemQty) => SystemQty = systemQty;

    /// <summary>Two-step transfer: what arrived, in the line unit (≤ Qty).</summary>
    public Result SetReceived(decimal receivedQty)
    {
        if (receivedQty < 0 || receivedQty > Qty)
        {
            return StockErrors.TransferReceivedExceedsSent;
        }

        ReceivedQty = receivedQty;
        return Result.Success();
    }

    public void SetSerialNumbers(IReadOnlyList<string> serials) => SerialNumbers = [.. serials];
}
