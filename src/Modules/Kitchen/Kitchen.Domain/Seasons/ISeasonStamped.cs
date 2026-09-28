namespace Kitchen.Domain.Seasons;

/// <summary>SE-A1 (N3/E3): a kitchen document header stamped with its kitchen's Active season when it is
/// created. <c>KitchenDbContext.SaveChangesAsync</c> stamps every Added one in one place; the create
/// handlers check first that an Active season exists (409 <c>Season.NoActiveSeason</c>).</summary>
internal interface ISeasonStamped
{
    Guid KitchenId { get; }

    Guid? SeasonId { get; }

    void StampSeason(Guid seasonId);
}
