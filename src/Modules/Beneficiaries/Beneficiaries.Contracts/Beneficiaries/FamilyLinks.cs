using BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Contracts;

/// <summary>BS-A4: the advisory-lock key for "a link to this beneficiary is being written" (shared) versus "this
/// beneficiary is being deleted" (exclusive). Postgres advisory locks are database-wide, so the same key taken on any
/// module's connection serialises against the others. A 16-bit tag (<c>0x424C</c>, "BL") in the high bits, the id's
/// random tail below - built like <c>LeaveEmployeeLock</c>.</summary>
public static class FamilyLinkLock
{
    private const long NamespaceTag = 0x424C;

    public static long KeyFor(Guid beneficiaryId)
    {
        Span<byte> bytes = stackalloc byte[16];
        beneficiaryId.TryWriteBytes(bytes);

        long tail = 0;
        for (int i = 10; i < 16; i++)
        {
            tail = (tail << 8) | bytes[i];
        }

        return (NamespaceTag << 48) | tail;
    }
}

public enum FamilyLinkState
{
    Ok = 0,
    NotFound = 1,
    Inactive = 2,
}

/// <summary>
/// BS-A4: the one check every path that WRITES a new link to a beneficiary makes (a distribution's or a return's
/// beneficiary, a meal line, an expense payee, a borrower, a sponsorship). It takes the SHARED
/// <see cref="FamilyLinkLock"/> on the caller's own connection - held until the caller's transaction ends - and
/// then reads the beneficiary. A delete holds the same key exclusively for its whole transaction, so either the delete
/// finishes first (the link sees <see cref="FamilyLinkState.NotFound"/>) or the link commits first (the delete's
/// usage probes see it and refuse). A delete only ever removes an INACTIVE beneficiary, and a new link is refused for
/// an inactive one, so an unchanged link a caller keeps is never this method's question.
/// </summary>
public static class FamilyLinkGuard
{
    /// <remarks>Requires an ambient transaction on <paramref name="db"/> (every command handler has one).</remarks>
    public static async Task<FamilyLinkState> CheckAsync(DbContext db, IFamilyDirectory directory, Guid beneficiaryId, CancellationToken ct = default)
    {
        await AdvisoryLock.AcquireSharedXactAsync(db, [FamilyLinkLock.KeyFor(beneficiaryId)], ct);
        IReadOnlyList<FamilyRef> found = await directory.GetAsync([beneficiaryId], ct);
        return found.Count == 0 ? FamilyLinkState.NotFound
            : found[0].IsActive ? FamilyLinkState.Ok
            : FamilyLinkState.Inactive;
    }
}

/// <summary>BS-A4: how many rows of one kind in one module point at a beneficiary. <see cref="ModuleAr"/> and
/// <see cref="KindAr"/> are Arabic display words (e.g. «المالية» / «كفالات»). BS-A8 (review M3): <see cref="Cancelled"/> is
/// the part of <see cref="Count"/> that is cancelled (or rejected), so the refusal can say «كفالات: 2 (منها 1 ملغاة)» - a
/// cancelled row still blocks the delete (the rule is unchanged).</summary>
public sealed record FamilyUsage(string ModuleAr, string KindAr, int Count, int Cancelled = 0);

/// <summary>
/// BS-A4: a module that stores beneficiary ids registers one of these (scoped). Before a beneficiary is deleted every
/// registered probe counts its rows pointing at it - every status, cancelled and draft included - and any count above
/// zero refuses the delete. <b>A new module that links beneficiaries must register a probe</b>, or a delete would leave
/// its rows pointing at nothing. Implementations are org-wide by design (a per-method AMS0002 pragma each).
/// </summary>
public interface IFamilyUsageProbe
{
    Task<IReadOnlyList<FamilyUsage>> CountAsync(Guid beneficiaryId, CancellationToken ct = default);
}

/// <summary>FAM-A3: the advisory-lock key for "a link to this family MEMBER is being written" (shared) versus "this member
/// is being deleted" (exclusive) - the <see cref="FamilyLinkLock"/> shape under tag <c>0x464D</c> ("FM").</summary>
public static class BeneficiaryLinkLock
{
    private const long NamespaceTag = 0x464D;

    public static long KeyFor(Guid memberId)
    {
        Span<byte> bytes = stackalloc byte[16];
        memberId.TryWriteBytes(bytes);

        long tail = 0;
        for (int i = 10; i < 16; i++)
        {
            tail = (tail << 8) | bytes[i];
        }

        return (NamespaceTag << 48) | tail;
    }
}

/// <summary>FAM-A3: the answer of <see cref="BeneficiaryLinkGuard.CheckAsync"/>.</summary>
public enum BeneficiaryLinkState
{
    Ok = 0,
    NotInFamily = 1,
    Inactive = 2,
}

/// <summary>
/// FAM-A3 (plan §2.5): the one check a path that WRITES a link to a named member makes (today: a sponsorship's
/// <c>BeneficiaryId</c>, at create, edit and activate). It takes the SHARED <see cref="BeneficiaryLinkLock"/> - the member
/// delete holds it exclusively - then reads the member: it must belong to <c>familyId</c> (a member of another family, or
/// none, is <see cref="BeneficiaryLinkState.NotInFamily"/>) and be Active.
/// </summary>
public static class BeneficiaryLinkGuard
{
    /// <remarks>Requires an ambient transaction on <paramref name="db"/> (every command handler has one).</remarks>
    public static async Task<BeneficiaryLinkState> CheckAsync(
        DbContext db, IFamilyDirectory directory, Guid memberId, Guid familyId, CancellationToken ct = default)
    {
        await AdvisoryLock.AcquireSharedXactAsync(db, [BeneficiaryLinkLock.KeyFor(memberId)], ct);
        BeneficiaryRef? member = (await directory.GetBeneficiariesByIdAsync([memberId], ct)).FirstOrDefault();
        return member is null || member.FamilyId != familyId ? BeneficiaryLinkState.NotInFamily
            : member.IsActive ? BeneficiaryLinkState.Ok
            : BeneficiaryLinkState.Inactive;
    }
}

/// <summary>
/// FAM-A3: a module that stores family-member ids registers one of these (scoped) - today Finance (sponsorships naming the
/// member). A member is deleted (a data-entry mistake only, plan §4.2) only when every probe counts zero; otherwise the
/// member gets a status instead. Same rules as <see cref="IFamilyUsageProbe"/>: every status counts, org-wide.
/// </summary>
public interface IBeneficiaryUsageProbe
{
    Task<IReadOnlyList<FamilyUsage>> CountAsync(Guid memberId, CancellationToken ct = default);

    /// <summary>FAM-A5 (F1): the LIVE documents naming the member - ones that would keep running for someone who died or
    /// left (Finance: Draft, Active and Suspended sponsorships). Empty when there are none. A member is recorded Deceased
    /// or Left only when every probe returns nothing.</summary>
    Task<IReadOnlyList<LiveBeneficiaryUsage>> LiveAsync(Guid memberId, CancellationToken ct = default);
}

/// <summary>FAM-A5 (F1): one kind of live document naming a member, with its document numbers (ordered).</summary>
public sealed record LiveBeneficiaryUsage(string ModuleAr, string KindAr, IReadOnlyList<string> Numbers);

/// <summary>
/// RD2 (redesign v2, P4/S2): the families list's «كفالات» column and its «مكفول / غير مكفول» facet and filter - how many
/// ACTIVE sponsorships each family has. Declared here by the consumer, implemented by Finance (the probe shape above).
/// <b>Org-wide counts only</b>: no amount, no sponsorship number, no fund - the family page's «الكفالات» tab stays the
/// fund-scoped Finance read. A family with no active sponsorship is absent from <see cref="CountActiveAsync"/>.
/// </summary>
public interface IFamilySponsorshipReader
{
    /// <summary>The active-sponsorship count per family, for the given families only (one grouped query).</summary>
    Task<IReadOnlyDictionary<Guid, int>> CountActiveAsync(IReadOnlyCollection<Guid> familyIds, CancellationToken ct = default);

    /// <summary>Every family with at least one active sponsorship (the facet and the filter, one query).</summary>
    Task<IReadOnlyList<Guid>> ActiveFamilyIdsAsync(CancellationToken ct = default);

    /// <summary>SPM (plan §5): per need line, the sponsorships linked to it with their monthly amount in
    /// <paramref name="month"/> (org-wide; the caller decides whether amounts are shown).</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<LinkedSponsorship>>> CoverageAsync(
        IReadOnlyCollection<Guid> needLineIds, DateOnly month, CancellationToken ct = default);

    /// <summary>SPM (plan §5, S8): the families (of the given ones, or all when null) with a sponsorship active in
    /// <paramref name="month"/> - a Monthly one counting that month, or a legacy one that is Active. Org-wide, ids only.</summary>
    Task<IReadOnlyList<Guid>> ActiveForFamiliesAsync(IReadOnlyCollection<Guid>? familyIds, DateOnly month, CancellationToken ct = default);
}
