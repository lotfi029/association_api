using BuildingBlocks.Messaging;

namespace Beneficiaries.Contracts;

/// <summary>SPM (plan §1, D-8): one «بند كفالة» - a need line of a household under a root flagged «قابل للكفالة».
/// <see cref="MonthlyAmount"/> is the line's monthly cost (a Monthly line's total; a Yearly line ÷ 12; a one-time line's
/// total). <see cref="Status"/> is the line status (<c>Open</c>/<c>Waiting</c>/<c>InProgress</c> = «مكفول»/<c>Fulfilled</c>/
/// <c>Cancelled</c>). <see cref="IsSensitive"/> lines are returned only to a caller with Members.Health.</summary>
public sealed record SponsorshipNeedLine(
    Guid Id, Guid NeedId, Guid FamilyId, string FamilyNumber, string FamilyNameAr, string? VillageNameAr,
    Guid? BeneficiaryId, string? BeneficiaryNameAr, Guid CategoryId, string CategoryNameAr, Guid RootId, string RootNameAr,
    decimal MonthlyAmount, string Status, string Priority, DateOnly StatusDate, DateOnly RequestedOn, bool IsSensitive);

/// <summary>SPM: the answer to "may a sponsorship point at this need line of this household".</summary>
public enum SponsorshipNeedCheck
{
    Ok = 0,
    NotFound = 1,
    NotInFamily = 2,
    NotSponsorable = 3,
    Closed = 4,

    /// <summary>A sensitive root and the caller lacks Members.Health.</summary>
    Forbidden = 5,
}

/// <summary>
/// SPM (plan §5): Beneficiaries' read of the «بنود كفالة» for Finance. Every method takes <c>includeSensitive</c> - the
/// caller passes whether its user holds <c>Inventory.Beneficiaries.Members.Health</c> (M6/S8): without it, lines under a
/// sensitive root are left out of every list and count, and <see cref="CheckAsync"/> answers Forbidden. Reads only;
/// org-wide (households are not fund-scoped).
/// </summary>
public interface ISponsorshipNeedDirectory
{
    Task<IReadOnlyList<SponsorshipNeedLine>> GetForFamilyAsync(Guid familyId, bool includeSensitive, CancellationToken ct = default);

    Task<IReadOnlyList<SponsorshipNeedLine>> GetAsync(IReadOnlyCollection<Guid> lineIds, bool includeSensitive, CancellationToken ct = default);

    /// <summary>Waiting lines, urgent first, then the longest waiting (status date), 1-based page.</summary>
    Task<(IReadOnlyList<SponsorshipNeedLine> Items, int Total)> GetWaitingAsync(int page, int pageSize, bool includeSensitive, CancellationToken ct = default);

    /// <summary>Households with at least one non-cancelled sponsorship need line (plan §0 «مستفيدون بلا كافل»).</summary>
    Task<IReadOnlyList<Guid>> GetHouseholdsWithNeedsAsync(bool includeSensitive, CancellationToken ct = default);

    Task<int> CountWaitingAsync(bool includeSensitive, CancellationToken ct = default);

    /// <summary>Waiting lines per household (the wizard's «n بانتظار كافل»).</summary>
    Task<IReadOnlyDictionary<Guid, int>> WaitingCountsAsync(IReadOnlyCollection<Guid> familyIds, bool includeSensitive, CancellationToken ct = default);

    /// <summary>M1: Open, Waiting and InProgress («مكفول») are sponsorable; Fulfilled and Cancelled are Closed.</summary>
    Task<SponsorshipNeedCheck> CheckAsync(Guid lineId, Guid familyId, bool includeSensitive, CancellationToken ct = default);

    /// <summary>Whether a need-tree node is a selectable node under a sponsorable, active root.</summary>
    Task<bool> IsSponsorableCategoryAsync(Guid categoryId, CancellationToken ct = default);
}

/// <summary>SPM: one sponsorship linked to a need line, as Finance reports it (amounts in the month asked).</summary>
public sealed record LinkedSponsorship(
    Guid SponsorshipId, string Number, Guid SponsorSupplierId, string SponsorNameAr, decimal MonthlyAmount, bool ActiveInMonth, string Status);

/// <summary>SPM: GET /api/families/{id}/sponsorship-needs - a line plus what covers it this month. Money fields
/// (<see cref="Covered"/>, the linked amounts) are null without Finance.Sponsorships.View (M6).</summary>
public sealed record FamilySponsorshipNeed(
    SponsorshipNeedLine Line, decimal? Covered, decimal? Uncovered, IReadOnlyList<LinkedSponsorship> Sponsorships);

public sealed record GetFamilySponsorshipNeedsQuery(Guid FamilyId) : IQuery<IReadOnlyList<FamilySponsorshipNeed>>;

/// <summary>SPM «+ بند كفالة»: a sponsorship need line on the household (person optional), saved «انتظار».
/// <see cref="CategoryId"/> is a selectable node under a sponsorable root.</summary>
public sealed record AddSponsorshipNeedRequest(Guid CategoryId, Guid? BeneficiaryId, decimal MonthlyAmount, string? Priority);
