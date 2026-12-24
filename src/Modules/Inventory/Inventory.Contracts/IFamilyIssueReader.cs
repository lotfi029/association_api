namespace Inventory.Contracts;

/// <summary>A finished stock issue to a family, or a return of one, with the items that were not given for a need.
/// <see cref="Status"/>: <c>Submitted</c> | <c>Cancelled</c>. <see cref="ExternalRefType"/> and <see cref="ExternalRefId"/> say which
/// other module asked for it (a return carries those of its issue).</summary>
public sealed record FamilyIssueRef(
    Guid Id, string Number, string Status, DateOnly PostingDate, bool IsReturn, Guid? WarehouseId, IReadOnlyList<string> ItemNamesAr,
    string? ExternalRefType, Guid? ExternalRefId);

/// <summary>The family file's «المساعدات»: every finished stock issue of a family, org-wide, no quantity or value. A line given for a
/// need is left out (the need itself is the record, and may be hidden from the reader), and so is a document with no other line.</summary>
public interface IFamilyIssueReader
{
    Task<IReadOnlyList<FamilyIssueRef>> GetAsync(IReadOnlyCollection<Guid> familyIds, CancellationToken ct = default);
}
