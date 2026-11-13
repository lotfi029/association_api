using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;

namespace Beneficiaries.Contracts;

// FC A3 (schema v5 §4, ERD v4 H1-H6, plan §4): the needs tree, needs, need lines, need documents and the waiting list.
// Health (F4): a SENSITIVE root's needs (and their lines, documents and money links) exist only for a caller holding
// Inventory.Beneficiaries.Members.Health - absent from every list, 404 on every by-id route, redacted in history.

/// <summary>One node of the needs tree. The rules (target, sensitivity, minimum age, social statuses) are set on a root and
/// inherited; on a child they are null/false.</summary>
public sealed record NeedCategoryNode(
    Guid Id, Guid? ParentId, string NameAr, int Level, string? Target, string? TargetAr, bool IsSensitive, int? MinAge,
    IReadOnlyList<Guid> SocialStatusIds, bool IsSelectable, string? DefaultUnit, decimal? DefaultUnitCost, int SortOrder,
    bool IsActive, IReadOnlyList<NeedCategoryNode> Children, bool IsSponsorable = false);

/// <summary>The tree, roots first by sort order. <see cref="IncludeInactive"/> is for Settings; the picker reads active
/// nodes only, and drops sensitive roots without Health.</summary>
public sealed record GetNeedTreeQuery(bool IncludeInactive) : IQuery<IReadOnlyList<NeedCategoryNode>>;

/// <summary>A root (no parent; <see cref="Target"/> required) or a child (under a level-1 or level-2 node; the root-only
/// fields must be empty).</summary>
public sealed record NeedCategoryRequest(
    Guid? ParentId, string NameAr, string? Target, bool IsSensitive, int? MinAge, IReadOnlyList<Guid>? SocialStatusIds,
    bool IsSelectable, string? DefaultUnit, decimal? DefaultUnitCost, int? SortOrder, bool IsSponsorable = false);

public sealed record CreateNeedCategoryCommand(NeedCategoryRequest Category) : ICommand<Guid>;

/// <summary>The parent never changes (no move across roots once used, schema §8).</summary>
public sealed record UpdateNeedCategoryCommand(Guid Id, NeedCategoryRequest Category) : ICommand;

public sealed record SetNeedCategoryActiveCommand(Guid Id, bool IsActive) : ICommand;

public sealed record NeedCategoryActiveRequest(bool IsActive);

public sealed record NeedLineDto(
    Guid Id, Guid CategoryId, string CategoryAr, string CategoryPathAr, string? Description, decimal Quantity, string? Unit,
    decimal UnitCost, decimal TotalCost, string Frequency, string FrequencyAr, DateOnly? StartDate, DateOnly? NeededBy,
    string? ProviderOrPlace, string Priority, string PriorityAr, string Status, string StatusAr, DateOnly StatusDate,
    string? StatusNote, string? Notes);

public sealed record NeedDocumentDto(
    Guid Id, Guid? NeedLineId, Guid AttachmentId, string Title, string OriginalName, string ContentType, long SizeBytes,
    bool IsImage, Guid DocumentTypeId, string DocumentTypeAr, DateOnly? DocumentDate, string? Note);

/// <summary>A need with its lines (open first, cancelled last - D6) and documents.</summary>
public sealed record NeedDto(
    Guid Id, string NeedNumber, Guid FamilyId, Guid? BeneficiaryId, string? BeneficiaryNameAr, Guid RootId, string RootAr,
    bool IsSensitive, string Status, string StatusAr, string Priority, string PriorityAr, DateOnly RequestedOn,
    decimal OneTimeCost, decimal MonthlyCost, int LinesCount, int OpenLinesCount, string? Notes,
    IReadOnlyList<NeedLineDto> Lines, IReadOnlyList<NeedDocumentDto> Documents);

public sealed record GetFamilyNeedsQuery(Guid FamilyId, Guid? RootId, Guid? BeneficiaryId, string? Status) : IQuery<IReadOnlyList<NeedDto>>;

public sealed record GetNeedQuery(Guid NeedId) : IQuery<NeedDto>;

/// <summary><c>POST /api/families/{id}/need-lines</c>: adds the line to the open need of (family, person, root) or opens
/// one. <see cref="Status"/> defaults to Open.</summary>
public sealed record NeedLineInput(
    Guid RootId, Guid? BeneficiaryId, Guid CategoryId, string? Description, decimal? Quantity, string? Unit, decimal? UnitCost,
    string? Frequency, DateOnly? StartDate, DateOnly? NeededBy, string? ProviderOrPlace, string? Priority, string? Status,
    string? Notes, bool MarkBeneficiaryWaiting = false, bool MarkFamilyWaiting = false);

public sealed record AddNeedLineCommand(Guid FamilyId, NeedLineInput Line) : ICommand<AddNeedLineResult>;

public sealed record AddNeedLineResult(Guid NeedId, string NeedNumber, bool Created, Guid LineId);

/// <summary>A line edit (not its status): the category stays under the need's root.</summary>
public sealed record NeedLineEdit(
    Guid CategoryId, string? Description, decimal? Quantity, string? Unit, decimal? UnitCost, string? Frequency,
    DateOnly? StartDate, DateOnly? NeededBy, string? ProviderOrPlace, string? Priority, string? Notes);

public sealed record UpdateNeedLineCommand(Guid LineId, NeedLineEdit Line) : ICommand;

/// <summary>W3: setting a line to Waiting asks whether to also mark the person (<see cref="MarkBeneficiaryWaiting"/>) and/or
/// the family (<see cref="MarkFamilyWaiting"/>) as waiting - never automatic.</summary>
public sealed record NeedLineStatusRequest(string Status, string? Note, bool MarkBeneficiaryWaiting = false, bool MarkFamilyWaiting = false);

public sealed record ChangeNeedLineStatusCommand(Guid LineId, NeedLineStatusRequest Request) : ICommand;

/// <summary>A data-entry fix: a line nothing refers to (no money line, no document) - a recorded BR-007 exception; a need
/// left with no line and no document goes with it. Otherwise 409 - cancel the line instead.</summary>
/// <summary>RVF: returns the stored paths of the documents removed with the need's last line - the endpoint deletes the
/// files after commit, like every other attachment delete.</summary>
public sealed record DeleteNeedLineCommand(Guid LineId) : ICommand<IReadOnlyList<string>>;

public sealed record NeedEditRequest(string Priority, string? Notes);

public sealed record UpdateNeedCommand(Guid NeedId, NeedEditRequest Request) : ICommand;

/// <summary>Multipart: the file + <c>documentTypeId</c>, <c>needLineId?</c>, <c>documentDate?</c>, <c>note?</c>, <c>title?</c>.
/// Stored by the existing attachment pipeline (same checks, same cap, same after-commit move).</summary>
public sealed record UploadNeedDocumentCommand(
    Guid NeedId, Guid DocumentTypeId, Guid? NeedLineId, DateOnly? DocumentDate, string? Note, string? Title,
    string OriginalFileName, byte[] Content) : ICommand<Guid>;

/// <summary>Removes the link AND the attachment row (the BS-A3 attachment exception); returns the stored path, whose file the
/// endpoint deletes after commit.</summary>
public sealed record DeleteNeedDocumentCommand(Guid NeedId, Guid DocumentId) : ICommand<string>;

/// <summary>One row of the waiting list (plan §4): a waiting family, person or need line. FC-FIX-2: <see cref="Priority"/> is
/// the family's priority (omitted when it has none); <see cref="LinePriority"/> (<c>Urgent</c>/<c>Normal</c>) is the need
/// line's own, lines only - the order of a line list.</summary>
public sealed record WaitingItem(
    string Kind, Guid FamilyId, string FamilyNumber, string FamilyNameAr, Guid? BeneficiaryId, string? BeneficiaryNameAr,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? NeedId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? NeedLineId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NeedNumber,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CategoryAr,
    DateOnly? Since, string? Reason, int DaysWaiting,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PriorityRef? Priority = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LinePriority = null);

/// <summary><c>GET /api/waiting-list?kind=family|beneficiary|line</c>, longest waiting first.</summary>
public sealed record GetWaitingListQuery(string Kind, string? SearchText, int? Page, int? PageSize) : IQuery<IReadOnlyList<WaitingItem>>;

/// <summary>The three counts, for the navigation badge.</summary>
public sealed record WaitingCounts(int Families, int Beneficiaries, int Lines, int Total);

public sealed record GetWaitingCountsQuery : IQuery<WaitingCounts>;
