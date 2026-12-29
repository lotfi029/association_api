using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Documents;

/// <summary>INV3 (plan P3): the five documents. DocType is "OpeningBalance", "PurchaseReceipt", "StockIssue",
/// "StockTransfer" or "StockAdjustment"; Status "Draft", "Submitted", "InTransit" or "Cancelled"; ReceiptKind "Purchase" or
/// "Donation"; IssueTo "Family", "Kitchen" or "Internal".</summary>
public sealed record DocumentHeaderInput(
    DateOnly PostingDate, Guid? SourceWarehouseId, Guid? TargetWarehouseId, string? ReceiptKind, Guid? SupplierId, string? IssueTo,
    Guid? FamilyId, Guid? BeneficiaryId, Guid? PurchaseOrderId, string? Reason, string? ReferenceNumber, string? Notes);

/// <summary>A line. Qty is in <see cref="UomId"/> (null = the item's stock unit). Rate is per line unit (OB / PR). SA lines
/// use CountedQty (stock unit). A lending item: SerialNumbers (PR / OB, one per stock unit) or AutoNumber, UnitIds (ST).
/// A return line names <see cref="ReturnAgainstLineId"/>. KPW: <see cref="UpdatePrice"/> on a purchase receipt line («تحديث سعر الصنف؟»)
/// makes the received price the item's price for the receipt's supplier.</summary>
public sealed record DocumentLineInput(
    Guid ItemId, Guid? UomId, decimal Qty, decimal? Rate, decimal? CountedQty, Guid? ReturnAgainstLineId, Guid? PurchaseOrderLineId,
    IReadOnlyList<string>? SerialNumbers, bool AutoNumber, IReadOnlyList<Guid>? UnitIds, string? Notes, bool UpdatePrice = false);

/// <summary>association_docs#249: Rate, ValuationRate and Amount (and the header's TotalValue) are null for a caller without
/// <c>Inventory.Reports.View</c>, except on a draft receipt or opening balance the caller may edit.</summary>
public sealed record DocumentLine(
    Guid Id, int LineNo, Guid ItemId, string ItemCode, string ItemNameAr, Guid UomId, decimal Qty, decimal ConversionFactor,
    decimal StockQty, Guid StockUomId, decimal? Rate, decimal? ValuationRate, decimal? Amount, decimal? SystemQty, decimal? CountedQty,
    decimal? Difference, decimal? ReceivedQty, decimal? Shortfall, Guid? ReturnAgainstLineId, Guid? PurchaseOrderLineId,
    IReadOnlyList<string>? SerialNumbers, IReadOnlyList<Guid>? UnitIds, bool IsLendable, string? Notes, bool UpdatePrice = false)
{
    /// <summary>association_docs#240: the serial numbers of the devices in <see cref="UnitIds"/>, in their order; a device with none is
    /// left out. Null on a line that names no devices: a receipt has the numbers it was given in <see cref="SerialNumbers"/>.</summary>
    public IReadOnlyList<string>? UnitSerials { get; init; }

    /// <summary>association_docs#239: what a return may still take back of this line, in the stock unit: what moved less what finished
    /// returns took back, and 0 of received devices (they leave by retirement). Null on a document that is not a finished receipt or
    /// issue.</summary>
    public decimal? LeftToReturn { get; init; }
}

public sealed record DocumentAttachment(Guid Id, string Kind, string OriginalName, string ContentType, long SizeBytes, Guid UploadedByEmployeeId, DateTime UploadedAtUtc);

public sealed record DocumentSummary(
    Guid Id, string Number, string DocType, string Status, DateOnly PostingDate, Guid? SourceWarehouseId, Guid? TargetWarehouseId,
    string? ReceiptKind, Guid? SupplierId, string? IssueTo, Guid? FamilyId, bool IsReturn, Guid? ReturnAgainstId, Guid? AmendedFromId,
    int LineCount, decimal? TotalValue, Guid? CreatedByEmployeeId, DateTime CreatedAtUtc, DateTime? SubmittedAtUtc, string? Reason = null)
{
    /// <summary>association_docs#237, on the lists only: why a draft cannot be finished, the first problem of its preview; null when it can.</summary>
    public string? BlockedReason { get; init; }

    /// <summary>association_docs#237, on the lists only: the one step this caller may take now - "submit", "dispatch", "receive", or
    /// "edit" for a draft that cannot be finished yet; null when there is none.</summary>
    public string? NextAction { get; init; }
}

public sealed record DocumentDetail(
    DocumentSummary Header, Guid? BeneficiaryId, Guid? PurchaseOrderId, string? Reason, string? ShortfallReason, string? ReferenceNumber,
    string? Notes, string? CancelReason, bool TwoStep, IReadOnlyList<DocumentLine> Lines,
    IReadOnlyList<DocumentAttachment> Attachments, IReadOnlyList<string> AllowedActions, string? Version = null,
    IReadOnlyList<Needs.DocumentNeedChip>? Needs = null)
{
    /// <summary>association_docs#239: the live copy that corrects this cancelled document; null when there is none the caller may see.</summary>
    public Guid? AmendedById { get; init; }
}

/// <summary>The effect on the balance: per (item, warehouse) the quantity and value before and after - what finishing the document will do,
/// or, of a finished one, what it did. association_docs#249: the rates and values (and the preview's AdjustmentValue) are null for a
/// caller without <c>Inventory.Reports.View</c>.</summary>
public sealed record DocumentPreviewRow(
    Guid ItemId, Guid WarehouseId, decimal QtyBefore, decimal QtyChange, decimal QtyAfter, decimal? RateBefore, decimal? RateAfter,
    decimal? ValueBefore, decimal? ValueChange, decimal? ValueAfter);

/// <summary>INV3-W6: <see cref="Problems"/> is what a reader sees - the endpoint replaces it with each
/// <see cref="ProblemErrors"/> entry's localized sentence (the same text ProblemDetails.detail would carry). The handler fills
/// both; <see cref="ProblemErrors"/> never leaves the server.</summary>
public sealed record DocumentPreview(
    bool CanSubmit, IReadOnlyList<DocumentPreviewRow> Rows, IReadOnlyList<string> Problems, decimal? AdjustmentValue,
    [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlyList<SharedKernel.Error>? ProblemErrors = null)
{
    /// <summary>association_docs#238: the lines that cannot be done, each with its own reason; <see cref="Rows"/> is then what the
    /// other lines do.</summary>
    public IReadOnlyList<DocumentLineProblem> LineProblems { get; init; } = [];

    /// <summary>association_docs#239, of a count only: what the warehouse has now of the item of each line, counted or not.</summary>
    public IReadOnlyList<DocumentLineBalance> LineBalances { get; init; } = [];
}

/// <summary>The balance (stock unit) of one line of a count, by its number from 1.</summary>
public sealed record DocumentLineBalance(int LineNo, decimal Qty);

/// <summary>Why one line (by its number, from 1) cannot be done. <see cref="Available"/> (stock unit) only when the balance is short.
/// The endpoint writes <see cref="Message"/>, as it does <see cref="DocumentPreview.Problems"/>.</summary>
public sealed record DocumentLineProblem(
    int LineNo, string Message, decimal? Available,
    [property: System.Text.Json.Serialization.JsonIgnore] SharedKernel.Error? Error = null);

public sealed record DocumentCreated(Guid Id, string Number, string Status);

/// <summary>INV3-W AF-5: <see cref="PurchaseOrderId"/> (PR receipts against one PO) and <see cref="ReceiptKind"/>
/// (Purchase | Donation) narrow the list too. association_docs#237: <see cref="Waiting"/> keeps what waits for an action - drafts and
/// transfers on their way. association_docs#235: so does <see cref="ItemId"/> - the documents with a line of
/// that item or of one of its variants.</summary>
public sealed record GetDocumentsQuery(
    string? DocType, string? Status, Guid? WarehouseId, DateOnly? From, DateOnly? To, string? Search, Guid? SupplierId, Guid? FamilyId,
    bool? IsReturn, int? Page = null, int? PageSize = null, Guid? PurchaseOrderId = null, string? ReceiptKind = null,
    bool? CreatedByMe = null, bool? Waiting = null, Guid? ItemId = null) : IQuery<IReadOnlyList<DocumentSummary>>;

/// <summary>INV3-W AF-4: one of a family's stock issues (or a return of one), org-wide - the «التوزيعات» tab. Quantity and value
/// are in the stock unit at the posting's valuation (negative for an issue, positive for a return). association_docs#249: the value is
/// null for a caller without <c>Inventory.Reports.View</c>.</summary>
public sealed record FamilyIssueItem(
    Guid Id, string Number, string Status, DateOnly PostingDate, bool IsReturn, Guid? WarehouseId, Guid? BeneficiaryId, int LineCount,
    decimal Qty, decimal? Value, bool HasProof, string? Notes, Guid? CreatedByEmployeeId, DateTime? SubmittedAtUtc);

/// <summary>INV3-W AF-4: <c>GET /api/inventory/families/{familyId}/issues</c> - submitted and cancelled issues of a family,
/// newest first, 0-based paging with <c>X-Total-Count</c>. Drafts are left out.</summary>
public sealed record GetFamilyIssuesQuery(Guid FamilyId, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<FamilyIssueItem>>;

/// <summary>INV3-W AF-1: a null <see cref="DocType"/> finds the document by id alone (<c>GET /api/inventory/documents/{id}</c>);
/// a document whose type the caller may not view answers 404, like one out of scope.</summary>
public sealed record GetDocumentQuery(string? DocType, Guid Id) : IQuery<DocumentDetail>;

public sealed record PreviewDocumentQuery(string DocType, Guid Id) : IQuery<DocumentPreview>;

/// <summary>association_docs#238: the same answer for a document that is only typed. Nothing is written. It needs its warehouses, and not
/// yet its supplier, its family or its reason. association_docs#239: with <see cref="ReturnAgainstId"/> it is a return of that receipt or
/// issue, in the warehouse of its original.</summary>
public sealed record PreviewDraftQuery(
    string DocType, DocumentHeaderInput Header, IReadOnlyList<DocumentLineInput>? Lines, Guid? ReturnAgainstId = null) : IQuery<DocumentPreview>;

public sealed record CreateDocumentCommand(string DocType, DocumentHeaderInput Header, IReadOnlyList<DocumentLineInput>? Lines) : ICommand<DocumentCreated>;

public sealed record UpdateDocumentHeaderCommand(string DocType, Guid Id, DocumentHeaderInput Header) : ICommand;

public sealed record ReplaceDocumentLinesCommand(string DocType, Guid Id, IReadOnlyList<DocumentLineInput> Lines) : ICommand;

public sealed record DeleteDocumentCommand(string DocType, Guid Id) : ICommand;

public sealed record SubmitDocumentCommand(string DocType, Guid Id) : ICommand<DocumentCreated>;

public sealed record DispatchTransferCommand(Guid Id) : ICommand<DocumentCreated>;

public sealed record ReceiveLineInput(Guid LineId, decimal ReceivedQty);

public sealed record ReceiveTransferCommand(Guid Id, IReadOnlyList<ReceiveLineInput>? Lines, string? ShortfallReason) : ICommand<DocumentCreated>;

public sealed record CancelDocumentCommand(string DocType, Guid Id, string Reason) : ICommand<DocumentCreated>;

public sealed record AmendDocumentCommand(string DocType, Guid Id) : ICommand<DocumentCreated>;

public sealed record CreateReturnCommand(string DocType, Guid Id) : ICommand<DocumentCreated>;

/// <summary>SA: load lines (all items with stock in the warehouse, a group, or the picked items) with a system qty snapshot.</summary>
public sealed record LoadAdjustmentLinesCommand(Guid Id, Guid? GroupId, IReadOnlyList<Guid>? ItemIds) : ICommand<int>;

public sealed record UploadDocumentAttachmentCommand(string DocType, Guid Id, string Kind, byte[] Content, string OriginalFileName) : ICommand<Guid>;

public sealed record RemoveDocumentAttachmentCommand(string DocType, Guid Id, Guid AttachmentId) : ICommand;

public sealed record DocumentAttachmentFile(string FullPath, string ContentType, string FileName);

public sealed record GetDocumentAttachmentFileQuery(string DocType, Guid Id, Guid AttachmentId) : IQuery<DocumentAttachmentFile>;
