using BuildingBlocks.Messaging;

namespace Inventory.Contracts.StockEntries;

// INV2 plan §2.7: the one movement document's API. Type, purpose, status and stock source travel as their enum names
// (Receipt / Issue / Transfer; Donation, Purchase, FamilyReturn, KitchenReturn, Family, Kitchen, SupplierReturn,
// InternalUse, Loss, Transfer; Draft, Submitted, InTransit, Cancelled; Any, Supplier, Association).

/// <summary>One line as the user enters it. <see cref="BatchId"/> on an Issue/Transfer line = an explicit batch
/// (needs <c>Inventory.Batches.OverrideAllocation</c>); null = automatic (FEFO at submit). On a FamilyReturn line it is
/// the issue's batch the goods go back into. <see cref="BatchNumber"/>/<see cref="ExpiryDate"/>/<see cref="UnitValue"/>
/// are receipt inputs. UOM: <see cref="UnitOfMeasureId"/> is the line's unit - null = the product's default unit (a
/// named batch's own unit on an Issue/Transfer/return line). A balance is per (product, unit).</summary>
public sealed record StockEntryLineInput(
    Guid ProductId, decimal Quantity, Guid? BatchId = null, string? BatchNumber = null, DateOnly? ExpiryDate = null,
    decimal? UnitValue = null, IReadOnlyList<string>? SerialNumbers = null, string? Notes = null, Guid? UnitOfMeasureId = null);

/// <summary>The header, shared by create and update.</summary>
public sealed record StockEntryHeaderInput(
    string EntryType, string Purpose, DateOnly PostingDate,
    Guid? SourceWarehouseId, Guid? TargetWarehouseId,
    Guid? SupplierId, Guid? FamilyId, Guid? BeneficiaryId, Guid? KitchenId, Guid? KitchenRequestId, Guid? PurchaseOrderId,
    Guid? SourceEntryId, string? StockSource, Guid? StockSourceSupplierId,
    string? Reason, string? ReferenceNumber, string? Notes);

public sealed record StockEntryCreated(Guid Id, string Number, string Status);

/// <summary>D1: <see cref="Submit"/> true = Save &amp; Submit in one request (needs <c>StockEntries.Submit</c> too).</summary>
public sealed record CreateStockEntryCommand(StockEntryHeaderInput Header, IReadOnlyList<StockEntryLineInput> Lines, bool Submit) : ICommand<StockEntryCreated>;

public sealed record UpdateStockEntryCommand(Guid Id, StockEntryHeaderInput Header, IReadOnlyList<StockEntryLineInput> Lines) : ICommand;

public sealed record DeleteStockEntryCommand(Guid Id) : ICommand;

public sealed record SubmitStockEntryCommand(Guid Id) : ICommand<StockEntryCreated>;

public sealed record ReceiveStockEntryItem(Guid ItemId, decimal ReceivedQuantity);

/// <summary>InTransit transfer or Draft kitchen return: <see cref="Items"/> null = everything as sent.</summary>
public sealed record ReceiveStockEntryCommand(Guid Id, IReadOnlyList<ReceiveStockEntryItem>? Items, string? Reason) : ICommand;

public sealed record CancelStockEntryCommand(Guid Id, string Reason) : ICommand;

public sealed record AmendStockEntryCommand(Guid Id) : ICommand<StockEntryCreated>;

public sealed record UploadStockEntryAttachmentCommand(Guid EntryId, string Kind, byte[] Content, string OriginalFileName) : ICommand<Guid>;

public sealed record RemoveStockEntryAttachmentCommand(Guid EntryId, Guid AttachmentId) : ICommand;

public sealed record StockEntrySummary(
    Guid Id, string Number, string EntryType, string Purpose, string Status, DateOnly PostingDate,
    Guid? SourceWarehouseId, Guid? TargetWarehouseId, Guid? SupplierId, Guid? FamilyId, Guid? KitchenId,
    string? PartyNameAr, int LineCount, decimal TotalQuantity, Guid? CreatedByEmployeeId, DateTime CreatedAtUtc);

public sealed record StockEntryPage(IReadOnlyList<StockEntrySummary> Items, int TotalCount, IReadOnlyDictionary<string, int> CountsByType);

public sealed record GetStockEntriesQuery(
    string? Type = null, string? Purpose = null, string? Status = null, Guid? WarehouseId = null, Guid? SupplierId = null,
    Guid? FamilyId = null, Guid? KitchenId = null, DateOnly? FromDate = null, DateOnly? ToDate = null, string? Q = null,
    int Page = 1, int PageSize = 20) : IQuery<StockEntryPage>;

public sealed record GetStockEntryQuery(Guid Id) : IQuery<StockEntryDetail>;

/// <summary>A user line (<see cref="LineNo"/>) and, after submit, the actual batch rows it became.</summary>
public sealed record StockEntryItemDetail(
    Guid Id, int LineNo, Guid ProductId, decimal Quantity, Guid? BatchId, string? BatchNumber, DateOnly? ExpiryDate,
    decimal? UnitValue, bool IsBatchOverridden, decimal? ReceivedQuantity, IReadOnlyList<string>? SerialNumbers, string? Notes,
    Guid? UnitOfMeasureId = null, string? UnitNameAr = null, bool? AllowsFractions = null);

public sealed record StockEntryLedgerRow(
    Guid Id, Guid ProductId, Guid WarehouseId, Guid BatchId, decimal Quantity, string TransactionType, DateTime TransactionDate,
    Guid? ReversalOfTransactionId);

public sealed record StockEntryAttachment(Guid Id, string Kind, string OriginalName, string ContentType, long SizeBytes, Guid UploadedByEmployeeId, DateTime CreatedAtUtc);

public sealed record StockEntryDetail(
    Guid Id, string Number, string EntryType, string Purpose, string Status, DateOnly PostingDate,
    Guid? SourceWarehouseId, Guid? TargetWarehouseId, Guid? SupplierId, Guid? FamilyId, Guid? BeneficiaryId,
    Guid? KitchenId, Guid? KitchenRequestId, Guid? PurchaseOrderId, Guid? ContributionKindId, Guid? SourceEntryId,
    string? ExternalRefType, Guid? ExternalRefId, string? ExternalRefNumber, Guid? AmendedFromId,
    string? StockSource, Guid? StockSourceSupplierId, string? Reason, string? ReferenceNumber, string? Notes, Guid? SeasonId,
    Guid? CreatedByEmployeeId, Guid? SubmittedByEmployeeId, DateTime? SubmittedAtUtc, DateOnly? ReceivedOn, Guid? ReceivedByEmployeeId,
    Guid? CancelledByEmployeeId, DateTime? CancelledAtUtc, string? CancelReason,
    IReadOnlyList<StockEntryItemDetail> Items, IReadOnlyList<StockEntryLedgerRow> Ledger, IReadOnlyList<StockEntryAttachment> Attachments,
    IReadOnlyList<string> AllowedActions);

/// <summary>The form's "available / batch" column: the FEFO rows a quantity would draw now.</summary>
public sealed record GetAllocationPreviewQuery(
    Guid WarehouseId, Guid ProductId, decimal Quantity, string? Purpose = null, string? StockSource = null, Guid? StockSourceSupplierId = null,
    Guid? SupplierId = null, Guid? UnitOfMeasureId = null) : IQuery<AllocationPreview>;

public sealed record AllocationPreviewRow(
    Guid BatchId, string BatchNumber, DateOnly? ExpiryDate, Guid? SupplierId, decimal Available, decimal Take, Guid? UnitOfMeasureId = null);

public sealed record AllocationPreview(decimal Available, decimal Shortfall, IReadOnlyList<AllocationPreviewRow> Rows);

/// <summary>An attachment's file to stream (download route).</summary>
public sealed record GetStockEntryAttachmentFileQuery(Guid EntryId, Guid AttachmentId) : IQuery<StockEntryAttachmentFile>;

public sealed record StockEntryAttachmentFile(string FullPath, string ContentType, string FileName);

/// <summary>D2: a warehouse whose incoming transfers wait for a receive (<c>Inventory.Warehouses.Update</c>).</summary>
public sealed record SetWarehouseRequireReceivingCommand(Guid WarehouseId, bool RequireReceiving) : ICommand;
