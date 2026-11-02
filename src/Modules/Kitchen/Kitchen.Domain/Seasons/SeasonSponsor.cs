using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Domain.Seasons;

/// <summary>SE-A1 (N2, E5c): a declared supporter of a whole season - a title sponsor, a cash pledge,
/// volunteers - with a free-text contribution. <see cref="SupplierId"/> is a bare Guid into
/// <c>sup.Suppliers</c> (no cross-schema FK). <see cref="PledgedAmount"/> is informational only
/// (accounting is deferred). Unique per (season, supplier, role). Its CRUD lands in SE-A3.</summary>
internal sealed class SeasonSponsor : Entity, IAuditable
{
    private SeasonSponsor()
    {
    }

    private SeasonSponsor(Guid seasonId, Guid supplierId, SeasonSponsorRole role, string? contributionAr, decimal? pledgedAmount, string? notes)
    {
        SeasonId = seasonId;
        SupplierId = supplierId;
        Role = role;
        ContributionAr = contributionAr;
        PledgedAmount = pledgedAmount;
        Notes = notes;
    }

    public Guid SeasonId { get; private set; }
    public Guid SupplierId { get; private set; }
    public SeasonSponsorRole Role { get; private set; }
    public string? ContributionAr { get; private set; }
    public decimal? PledgedAmount { get; private set; }
    public string? Notes { get; private set; }

    public static Result<SeasonSponsor> Create(Guid seasonId, Guid supplierId, SeasonSponsorRole role, string? contributionAr, decimal? pledgedAmount, string? notes)
    {
        if (seasonId == Guid.Empty || supplierId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return new SeasonSponsor(seasonId, supplierId, role, contributionAr, pledgedAmount, notes);
    }

    /// <summary>No hard delete (BR-007): a supporter is deactivated or reactivated.</summary>
    public void ChangeActive(bool isActive) => SetActive(isActive);

    public void Update(string? contributionAr, decimal? pledgedAmount, string? notes)
    {
        ContributionAr = contributionAr;
        PledgedAmount = pledgedAmount;
        Notes = notes;
    }
}
