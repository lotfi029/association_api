namespace Finance.Contracts.Parties;

/// <summary>Where a Finance document made from a sponsorship document stands.</summary>
public enum SponsorshipDocumentState : byte
{
    /// <summary>No Finance document yet (the outbox has not delivered it).</summary>
    None = 0,
    Waiting = 1,
    Posted = 2,
    Rejected = 3,
    Cancelled = 4,
    Reversed = 5,
}

/// <summary>
/// What the sponsorship engine (Beneficiaries) reads from Finance: what a program can still pay, and where the documents of its
/// payments and orders stand. Read-only and org-wide: the engine is org-wide by owner decision, and only ids and amounts leave.
/// </summary>
public interface ISponsorshipMoneyReader
{
    /// <summary>What each program's pocket can still pay: its posted balance, with the program's own payments and orders that wait to be
    /// posted counted as if they were (association_docs#222). For deciding only: never shown.</summary>
    Task<IReadOnlyDictionary<Guid, decimal>> GetProgramMoneyAsync(IReadOnlyCollection<Guid> fundIds, CancellationToken ct);

    /// <summary>The state of the Finance document made from each sponsorship document id (payment or order).</summary>
    Task<IReadOnlyDictionary<Guid, SponsorshipDocumentState>> GetDocumentStatesAsync(
        IReadOnlyCollection<Guid> sourceIds, CancellationToken ct);
}
