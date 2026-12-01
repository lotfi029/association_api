namespace Inventory.Contracts;

/// <summary>SE-3 (sponsor engine): the stock issues Inventory created for a Finance program order, by the order's group ids
/// (<c>ExternalRefType = "ProgramOrder"</c>). Finance reads only the status and number of its own groups - org-wide by design.</summary>
public interface IProgramIssueReader
{
    Task<IReadOnlyList<ProgramIssueRef>> GetAsync(IReadOnlyCollection<Guid> groupIds, CancellationToken ct = default);

    /// <summary>SE-4: the donation receipts Inventory made for a program's goods contributions (<c>ExternalRefType =
    /// "ProgramDonation"</c>), by contribution id; <see cref="ProgramIssueRef.GroupId"/> is the contribution id.</summary>
    Task<IReadOnlyList<ProgramIssueRef>> GetDonationsAsync(IReadOnlyCollection<Guid> contributionIds, CancellationToken ct = default);

    /// <summary>SPN: the issues made for another external reference type (the sponsorship engine's <c>SponsorOrder</c>).</summary>
    Task<IReadOnlyList<ProgramIssueRef>> GetByTypeAsync(string refType, IReadOnlyCollection<Guid> groupIds, CancellationToken ct = default);
}

/// <summary><see cref="Status"/> is the document status name (Draft, Submitted, Cancelled).</summary>
public sealed record ProgramIssueRef(Guid GroupId, Guid DocumentId, string Number, string Status);
