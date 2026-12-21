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
/// tags computed on read (N1: <c>Incomplete</c> only; the stock and document tags come with N2-N4).</summary>
public sealed record NeedDto(
    Guid Id, string Number, Guid FamilyId, string FamilyNumber, string FamilyNameAr, Guid? BeneficiaryId, string? BeneficiaryNameAr,
    Guid CategoryId, string CategoryAr, string CategoryPathAr, Guid RootId, bool IsSensitive, string Kind, string KindAr,
    Guid? ItemId, string? ItemNameAr, string? UnitNameAr, decimal? Quantity, Guid? WarehouseId, string? ReceiverName,
    string? ReceiverNationalId, string? ReceiverPhone, string? PeriodType, decimal? Amount, Guid? AccountId, Guid? FundId,
    Guid? ExpenseCategoryId, string? Description, string Priority, string PriorityAr, DateOnly? NeededBy, string Status,
    string StatusAr, DateOnly StatusDate, string? StatusReason, string? CompletedByDocType, Guid? CompletedByDocId,
    string? CompletedByDocNumber, string? Notes, DateTime CreatedAtUtc, IReadOnlyList<string> Tags, IReadOnlyList<string> Missing,
    NeedSourceExpenseLineDto? SourceExpenseLine);

/// <summary>D27: the expense line a need was converted from (null when made directly, or when the line was deleted).</summary>
public sealed record NeedSourceExpenseLineDto(Guid Id, string TypeNameAr);

public sealed record NeedDetailDto(NeedDto Need, IReadOnlyList<NeedDocumentDto> Documents);

public sealed record GetFamilyNeedsQuery(Guid FamilyId, Guid? BeneficiaryId, string? Status) : IQuery<IReadOnlyList<NeedDto>>;

public sealed record GetNeedQuery(Guid NeedId) : IQuery<NeedDetailDto>;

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
