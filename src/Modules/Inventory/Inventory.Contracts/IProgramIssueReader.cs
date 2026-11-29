namespace Inventory.Contracts;

/// <summary>SE-3 (sponsor engine): the stock issues Inventory created for a Finance program order, by the order's group ids
/// (<c>ExternalRefType = "ProgramOrder"</c>). Finance reads only the status and number of its own groups - org-wide by design.</summary>
public interface IProgramIssueReader
{
    Task<IReadOnlyList<ProgramIssueRef>> GetAsync(IReadOnlyCollection<Guid> groupIds, CancellationToken ct = default);
}

/// <summary><see cref="Status"/> is the document status name (Draft, Submitted, Cancelled).</summary>
public sealed record ProgramIssueRef(Guid GroupId, Guid DocumentId, string Number, string Status);
