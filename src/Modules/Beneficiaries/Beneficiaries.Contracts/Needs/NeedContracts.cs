using BuildingBlocks.Messaging;

namespace Beneficiaries.Contracts.Needs;

// NWF (04-api.md "Beneficiaries"): one need = one item with a type fixed by its input kind (D1/D2). Health (F4): a need under
// a sensitive root exists only for a caller holding Inventory.Beneficiaries.Members.Health - absent from lists, 404 by id.

/// <summary>The names the API uses (the stored values are smallints; 03-schema.md).</summary>
public static class NeedKindNames
{
    public const string Issue = "Issue";
    public const string Lending = "Lending";
    public const string Finance = "Finance";
}

/// <summary>What the user picks (D2): «مخزني» or «مالي». The server stores Issue or Lending from the item's lending flag.</summary>
public static class NeedInputKinds
{
    public const string Inventory = "Inventory";
    public const string Finance = "Finance";
}

public static class NeedStatusNames
{
    public const string Draft = "Draft";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
    public const string Reversed = "Reversed";
    public const string Returned = "Returned";
}

/// <summary>The completing document's type, stored on the need (<c>CompletedByDocType</c>) and carried by the events.</summary>
public static class NeedDocTypes
{
    public const string StockIssue = "StockIssue";
    public const string Lending = "Lending";
    public const string Expense = "Expense";
}

/// <summary>NWF (04 <c>NeedInput</c>): create and Draft edit. Empty document fields are allowed - the need is saved «بيانات
/// ناقصة». <see cref="AccountId"/> is honoured only for a caller with Finance.Transactions.View and an account in their funds.</summary>
public sealed record NeedInput(
    Guid? BeneficiaryId, Guid CategoryId, string Kind, Guid? ItemId, decimal? Quantity, Guid? WarehouseId, string? ReceiverName,
    string? ReceiverNationalId, string? ReceiverPhone, string? PeriodType, decimal? Amount, Guid? AccountId, Guid? ExpenseCategoryId,
    string? Description, string? Priority, DateOnly? NeededBy, string? Notes);

public sealed record CreateNeedCommand(Guid FamilyId, NeedInput Need) : ICommand<NeedCreated>;

public sealed record NeedCreated(Guid Id, string Number);

/// <summary>Draft: every field. A final need: only <c>notes</c> may differ (D15); anything else is 409 Need.NotDraft.</summary>
public sealed record UpdateNeedCommand(Guid NeedId, NeedInput Need) : ICommand;

public sealed record NeedCancelRequest(string Reason);

public sealed record CancelNeedCommand(Guid NeedId, string Reason) : ICommand;

/// <summary>D13: returns the stored paths of the need's own attachments (the endpoint deletes the files after commit).</summary>
public sealed record DeleteNeedCommand(Guid NeedId) : ICommand<IReadOnlyList<string>>;

public sealed record NeedDocumentDto(
    Guid Id, Guid AttachmentId, string Title, string OriginalName, string ContentType, long SizeBytes, bool IsImage,
    Guid DocumentTypeId, string DocumentTypeAr, DateOnly? DocumentDate, string? Note);

/// <summary>One need as every read returns it. <see cref="Amount"/> is null (never 0) without Finance.Transactions.View.
/// <see cref="Missing"/> holds the Arabic names of the empty document fields («بيانات ناقصة»); <see cref="Tags"/> the live
/// tags computed on read (N1: <c>Incomplete</c> only; the stock and document tags come with N2-N4). <see cref="Turn"/>
/// (<see cref="NeedTurnNames"/>) is whose turn the need is for this caller and <see cref="WaitsFor"/> (<c>Stock</c> | <c>Finance</c>
/// | <c>Data</c>) whom it waits for when it is someone else's; both null where no caller is asked about (the family file).</summary>
public sealed record NeedDto(
    Guid Id, string Number, Guid FamilyId, string FamilyNumber, string FamilyNameAr, Guid? BeneficiaryId, string? BeneficiaryNameAr,
    Guid CategoryId, string CategoryAr, string CategoryPathAr, Guid RootId, bool IsSensitive, string Kind, string KindAr,
    Guid? ItemId, string? ItemNameAr, string? UnitNameAr, decimal? Quantity, Guid? WarehouseId, string? ReceiverName,
    string? ReceiverNationalId, string? ReceiverPhone, string? PeriodType, decimal? Amount, Guid? AccountId, Guid? FundId,
    Guid? ExpenseCategoryId, string? Description, string Priority, string PriorityAr, DateOnly? NeededBy, string Status,
    string StatusAr, DateOnly StatusDate, string? StatusReason, string? CompletedByDocType, Guid? CompletedByDocId,
    string? CompletedByDocNumber, string? Notes, DateTime CreatedAtUtc, IReadOnlyList<string> Tags, IReadOnlyList<string> Missing,
    NeedSourceExpenseLineDto? SourceExpenseLine, decimal? FreeQty = null, int? WaitingOnItem = null,
    string? Turn = null, string? WaitsFor = null);

/// <summary>D27: the expense line a need was converted from (null when made directly, or when the line was deleted).</summary>
public sealed record NeedSourceExpenseLineDto(Guid Id, string TypeNameAr);

/// <summary>One need for the window. <see cref="Documents"/> are its attachments; <see cref="Stock"/> the stock card of a
/// Draft inventory need (null otherwise); <see cref="MadeDocuments"/> every document made from it (N4).</summary>
public sealed record NeedDetailDto(
    NeedDto Need, IReadOnlyList<NeedDocumentDto> Documents, NeedStockCard? Stock = null, IReadOnlyList<NeedMadeDocument>? MadeDocuments = null);

public sealed record GetFamilyNeedsQuery(Guid FamilyId, Guid? BeneficiaryId, string? Status) : IQuery<IReadOnlyList<NeedDto>>;

public sealed record GetNeedQuery(Guid NeedId) : IQuery<NeedDetailDto>;

/// <summary>NWF N4: the need window's stock card - free stock of the need's item (all family warehouses, D7), per
/// warehouse, and the open purchase orders for it. Free quantity in the stock unit; free units for a lendable item.</summary>
public sealed record NeedStockCard(decimal FreeQty, int FreeUnits, IReadOnlyList<NeedStockWarehouse> Warehouses, IReadOnlyList<string> OpenOrderNumbers);

public sealed record NeedStockWarehouse(Guid WarehouseId, string WarehouseNameAr, decimal FreeQty, int FreeUnits);

/// <summary>NWF N4: one document made from a need. <see cref="Module"/>: <c>Inventory</c> | <c>Finance</c>;
/// <see cref="DocType"/>: <c>StockIssue</c> | <c>Lending</c> | <c>PurchaseOrder</c> | <c>Expense</c>; <see cref="Status"/>
/// is the module's own code (Finance: Draft | Posted | Reversed | Cancelled | Rejected).</summary>
public sealed record NeedMadeDocument(string Module, string DocType, Guid Id, string Number, string Status);

/// <summary>NWF N4 (04 "Beneficiaries"): the dashboard filters, shared by the list and the facets. <see cref="Kind"/>:
/// <c>Issue</c> | <c>Lending</c> | <c>Finance</c> | <c>Inventory</c> (issue or lending); <see cref="Status"/> a need status;
/// <see cref="Tag"/> a live tag (<see cref="NeedTagNames"/>); <see cref="Priority"/> <c>Urgent</c> | <c>Normal</c>;
/// <see cref="From"/> / <see cref="To"/> the creation day (Cairo), inclusive; <see cref="Search"/> the need number, the family
/// name or number, or the person's name; <see cref="Turn"/> a <see cref="NeedTurnNames"/> (<c>Done</c> is listed newest first).</summary>
public sealed record NeedBoardFilter(
    Guid? FamilyId = null, Guid? BeneficiaryId = null, string? Kind = null, string? Status = null, string? Tag = null,
    Guid? ItemId = null, string? Priority = null, DateOnly? From = null, DateOnly? To = null, string? Search = null,
    string? Turn = null);

/// <summary><c>GET /api/needs</c>: the dashboard list, ordered Priority → CreatedAtUtc → Id; optional paging.</summary>
public sealed record GetNeedsQuery(NeedBoardFilter Filter, int? Page, int? PageSize) : IQuery<IReadOnlyList<NeedDto>>;

/// <summary><c>GET /api/needs/facets</c>: the tiles. <see cref="ByStatus"/> counts every status (the status chips); the
/// Draft tags count Draft needs only; <see cref="CompletedThisMonth"/> = Completed with a status date in the current Cairo
/// month; <see cref="ByTurn"/> the work list's tabs for this caller. The facets apply every filter except <c>status</c>,
/// <c>tag</c> and <c>turn</c> (their own dimensions), so each count equals the
/// list's total for that status or for <c>status=Draft&amp;tag=…</c>.</summary>
public sealed record NeedFacets(
    IReadOnlyDictionary<string, int> ByStatus, int Total, int Available, int Unavailable, int Buying, int Incomplete,
    int AwaitingCompletion, int CompletedThisMonth, IReadOnlyDictionary<string, int> ByTurn);

/// <summary>The work list's tabs: «ما يمكنني تنفيذه الآن», «يحتاج خطوة مني», «بانتظار غيري», «منتهية».</summary>
public static class NeedTurnNames
{
    public const string Now = "Now";
    public const string Step = "Step";
    public const string Other = "Other";
    public const string Done = "Done";
}

/// <summary>What a new need starts with: the default warehouse, account and expense category, names only (no balance), so the form
/// can show them to a caller who can't open Inventory or Finance. Null = none set.</summary>
public sealed record NeedDefaults(
    Guid? WarehouseId, string? WarehouseNameAr, Guid? AccountId, string? AccountNameAr, Guid? ExpenseCategoryId, string? ExpenseCategoryNameAr);

public sealed record GetNeedDefaultsQuery : IQuery<NeedDefaults>;

/// <summary>What a warehouse can give of an item now: <see cref="FreeQty"/> for an issue, <see cref="FreeUnits"/> for a lending.</summary>
public sealed record NeedWarehouseStock(Guid WarehouseId, decimal FreeQty, int FreeUnits);

public sealed record NeedItemStock(Guid ItemId, IReadOnlyList<NeedWarehouseStock> Warehouses);

/// <summary><c>GET /api/needs/stock?itemIds=…</c> (1-50): the free stock of items a form is about to ask for, before any need
/// exists. Quantities only, like «المتاح» on a need.</summary>
public sealed record GetNeedStockQuery(IReadOnlyList<Guid> ItemIds) : IQuery<IReadOnlyList<NeedItemStock>>;

public sealed record GetNeedFacetsQuery(NeedBoardFilter Filter) : IQuery<NeedFacets>;

/// <summary><c>GET /api/needs/became-available</c>: Draft inventory needs tagged «متاح» (so with no document), in the
/// dashboard order; its <c>X-Total-Count</c> is the sidebar badge <c>needsAvailable</c>.</summary>
public sealed record GetNeedsBecameAvailableQuery(int? Page, int? PageSize) : IQuery<IReadOnlyList<NeedDto>>;

/// <summary>Live tag names (01-product.md "Tags"); computed on read, never stored.</summary>
public static class NeedTagNames
{
    public const string Available = "Available";
    public const string Unavailable = "Unavailable";
    public const string Buying = "Buying";
    public const string Incomplete = "Incomplete";
    public const string AwaitingCompletion = "AwaitingCompletion";
    public const string PartlyReturned = "PartlyReturned";
}

/// <summary>D28: what happens to the expense line when it becomes a need: it stays open, it is completed now, or it is
/// completed when the need becomes Completed.</summary>
public static class ExpenseAfterConvertNames
{
    public const string Keep = "Keep";
    public const string CompleteNow = "CompleteNow";
    public const string CompleteWithNeed = "CompleteWithNeed";
}

/// <summary>D26: one expense line and the need made from it (<see cref="AfterConvert"/> = an <c>ExpenseAfterConvertNames</c>
/// name). The need's link to the line is set by the server, never by <see cref="NeedInput"/>.</summary>
public sealed record ExpenseToNeedLine(Guid ExpenseLineId, NeedInput Need, string AfterConvert);

public sealed record ConvertExpensesToNeedsRequest(IReadOnlyList<ExpenseToNeedLine> Lines);

/// <summary>04 "Family expenses → needs": all or nothing, 1-50 lines. A refused request answers the first refused row's error
/// with <c>extensions.rows</c> = every refused row as <c>{ index, code }</c>.</summary>
public sealed record ConvertExpensesToNeedsCommand(Guid FamilyId, IReadOnlyList<ExpenseToNeedLine> Lines) : ICommand<IReadOnlyList<NeedCreated>>;
