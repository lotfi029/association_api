namespace Notifications.Contracts.Drafts;

/// <summary>A document that its maker has not finished (association_docs#303).</summary>
/// <param name="KindAr">The kind of document, as «أكمل ما بدأته» of «الرئيسية» calls it. Never whom or what it is for.</param>
/// <param name="FinishedBy">Whoever finishes it holds at least one of these permissions.</param>
public sealed record UnfinishedDraft(Guid RecordId, string KindAr, Guid MadeBy, IReadOnlyList<string> FinishedBy)
{
    /// <summary>The fund its maker must still reach.</summary>
    public Guid? FundId { get; init; }

    /// <summary>Its maker must reach every fund.</summary>
    public bool AllFunds { get; init; }
}

/// <summary>
/// A module's answer to "which documents are drafts still?", for every one it shows in «أكمل ما بدأته». Kind 39 is one kind over all
/// modules, and what waits of a kind has one answer: this is each module's part of it, and the center makes the whole. Registered with the
/// waiting sources (<see cref="Waiting.WaitingSourceRegistration.AddWaitingSources"/>). Nobody is signed in, so it covers everyone.
/// </summary>
public interface IDraftSource
{
    /// <summary>The drafts that a person made before this moment.</summary>
    Task<IReadOnlyList<UnfinishedDraft>> GetAsync(DateTime madeBeforeUtc, CancellationToken ct = default);
}
