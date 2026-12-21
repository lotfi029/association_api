using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;

namespace Beneficiaries.Contracts;

// FC A3 (schema v5 §4, ERD v4 H1-H6, plan §4): the needs tree, need documents and the waiting list. NWF: the needs
// themselves are in Needs/NeedContracts.cs (the line era is gone).
// Health (F4): a SENSITIVE root's needs (and their documents and money links) exist only for a caller holding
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

/// <summary>Multipart: the file + <c>documentTypeId</c>, <c>documentDate?</c>, <c>note?</c>, <c>title?</c>. Stored by the
/// existing attachment pipeline (same checks, same cap, same after-commit move). NWF: keyed by the need only.</summary>
public sealed record UploadNeedDocumentCommand(
    Guid NeedId, Guid DocumentTypeId, DateOnly? DocumentDate, string? Note, string? Title,
    string OriginalFileName, byte[] Content) : ICommand<Guid>;

/// <summary>Removes the link AND the attachment row (the BS-A3 attachment exception); returns the stored path, whose file the
/// endpoint deletes after commit.</summary>
public sealed record DeleteNeedDocumentCommand(Guid NeedId, Guid DocumentId) : ICommand<string>;

/// <summary>One row of the waiting list (plan §4): a waiting family, person or need. NWF (Q1): the third kind is
/// «احتياجات غير متاحة» - Draft inventory needs tagged «غير متاح». <see cref="Priority"/> is the family's priority (omitted when
/// it has none); <see cref="NeedPriority"/> (<c>Urgent</c>/<c>Normal</c>) is the need's own, needs only.</summary>
public sealed record WaitingItem(
    string Kind, Guid FamilyId, string FamilyNumber, string FamilyNameAr, Guid? BeneficiaryId, string? BeneficiaryNameAr,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? NeedId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NeedNumber,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CategoryAr,
    DateOnly? Since, string? Reason, int DaysWaiting,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PriorityRef? Priority = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NeedPriority = null);

/// <summary>The waiting list kinds (<c>GET /api/waiting-list?kind=</c>).</summary>
public static class WaitingKinds
{
    public const string Family = "family";
    public const string Beneficiary = "beneficiary";

    /// <summary>NWF (Q1): Draft inventory needs tagged «غير متاح».</summary>
    public const string Need = "need";
}

/// <summary><c>GET /api/waiting-list?kind=family|beneficiary|need</c>, longest waiting first.</summary>
public sealed record GetWaitingListQuery(string Kind, string? SearchText, int? Page, int? PageSize) : IQuery<IReadOnlyList<WaitingItem>>;

/// <summary>The three counts, for the navigation badge. <see cref="Needs"/> = Draft inventory needs tagged «غير متاح».</summary>
public sealed record WaitingCounts(int Families, int Beneficiaries, int Needs, int Total);

public sealed record GetWaitingCountsQuery : IQuery<WaitingCounts>;
