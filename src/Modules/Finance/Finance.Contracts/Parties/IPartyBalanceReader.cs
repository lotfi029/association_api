namespace Finance.Contracts.Parties;

/// <summary>A sponsor's party account (opened the first time money was attributed to him).</summary>
/// <para>PTY rule 10: <c>Closed</c> - a closed account takes no new money (the engine refuses an execute for it).</para>
public sealed record SponsorPartyAccount(Guid SupplierId, Guid AccountId, bool Closed = false);

/// <summary>One pocket of a party in one fund: its posted balance (Σ In − Σ Out of <c>fin.PartyLedger</c>). A null
/// <see cref="SponsorshipId"/> is the free pocket «رصيد حر».</summary>
public sealed record PartyPocketBalance(Guid AccountId, Guid? SponsorshipId, decimal Posted);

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
/// PTY phase 2: the sponsorship engine (Beneficiaries) reads sponsor money from Finance - posted money only. Read-only and
/// org-wide: the engine is org-wide by owner decision, and only ids and amounts leave. The caller takes
/// <see cref="PartyLocks.PocketKey"/> for every account it may spend from before it reads <see cref="GetPocketsAsync"/>.
/// </summary>
public interface IPartyBalanceReader
{
    /// <summary>The opened accounts of these sponsors (a sponsor with no account has no money yet).</summary>
    Task<IReadOnlyList<SponsorPartyAccount>> GetSponsorAccountsAsync(IReadOnlyCollection<Guid> supplierIds, CancellationToken ct);

    /// <summary>The association's account id, or null while it is not opened.</summary>
    Task<Guid?> GetAssociationAccountIdAsync(CancellationToken ct);

    /// <summary>Every non-zero pocket of these accounts in one fund.</summary>
    Task<IReadOnlyList<PartyPocketBalance>> GetPocketsAsync(Guid fundId, IReadOnlyCollection<Guid> accountIds, CancellationToken ct);

    /// <summary>The optional spending caps of these sponsorship pockets in one fund (no row = no cap).</summary>
    Task<IReadOnlyDictionary<(Guid AccountId, Guid SponsorshipId), decimal>> GetSpendLimitsAsync(
        Guid fundId, IReadOnlyCollection<Guid> accountIds, CancellationToken ct);

    /// <summary>What each program's pocket can still pay: its posted balance, with the program's own payments and orders that wait to be
    /// posted counted as if they were (association_docs#222). For deciding only: never shown.</summary>
    Task<IReadOnlyDictionary<Guid, decimal>> GetProgramMoneyAsync(IReadOnlyCollection<Guid> fundIds, CancellationToken ct);

    /// <summary>The state of the Finance document made from each sponsorship document id (payment or order).</summary>
    Task<IReadOnlyDictionary<Guid, SponsorshipDocumentState>> GetDocumentStatesAsync(
        IReadOnlyCollection<Guid> sourceIds, CancellationToken ct);
}
