namespace Kitchen.Contracts;

/// <summary>SE-A1 (N4): Inventory stamps kitchen-store purchase orders and receipts with the kitchen's
/// Active season, and names seasons on its DTOs. Implemented <c>internal</c> in
/// <c>Kitchen.Infrastructure</c>, <c>AsNoTracking</c>.</summary>
public interface IKitchenSeasonReader
{
    /// <summary>The kitchen's Active season, or null (then no new kitchen-store document may be created).</summary>
    Task<Guid?> GetActiveSeasonIdAsync(Guid kitchenId, CancellationToken ct = default);

    Task<IReadOnlyList<SeasonRef>> GetAsync(IReadOnlyCollection<Guid> seasonIds, CancellationToken ct = default);

    /// <summary>Finance F6: the season picker on a Kitchen-fund document - one kitchen's seasons (or every kitchen's when
    /// <paramref name="kitchenId"/> is null), a code/name search, newest start date first, at most <paramref name="take"/>.
    /// Every status is returned (a historic season is a valid dimension, plan §2).</summary>
    Task<IReadOnlyList<SeasonRef>> SearchAsync(Guid? kitchenId, string? search, int take, CancellationToken ct = default);
}

public sealed record SeasonRef(Guid Id, string Code, string NameAr, Guid KitchenId, string Status);
