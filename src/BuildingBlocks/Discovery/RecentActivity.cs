namespace BuildingBlocks.Discovery;

/// <summary>DA-3: one event of the recent activity feed — when, who (an employee id the aggregator names), what (Arabic)
/// and the client path that opens the subject.</summary>
public sealed record ActivityEntry(DateTime AtUtc, Guid? ActorEmployeeId, string TextAr, string Link);

/// <summary>DA-3: a module's contribution to <c>GET /api/activity</c>, read from its existing insert-only history (never a
/// new table): only with the source's View permission, and only events the caller's scope already shows.</summary>
public interface IRecentActivitySource
{
    Task<IReadOnlyList<ActivityEntry>> RecentAsync(int take, CancellationToken ct = default);
}
