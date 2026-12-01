using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Sponsorships;
using Beneficiaries.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features.Spn;

/// <summary>SPN: the one place an end cascades - a need takes its live assignment with it; a sponsor's needs go to the pool;
/// an assignment that ends puts its need back to Approved. Lock order everywhere: sponsorship → members → needs → assignments.</summary>
internal static class SpnLifecycle
{
    /// <summary>Ends the need (Cancelled when never approved) and its live assignment. The caller locked the need.</summary>
    public static async Task<Result> EndNeedAsync(
        BeneficiariesDbContext db, SponsorNeed need, DateOnly on, string reason, Guid employeeId, TimeProvider timeProvider, CancellationToken ct)
    {
        Result ended = need.End(on, reason);
        if (ended.IsFailure)
        {
            return ended;
        }

        List<Guid> live = await db.NeedAssignments.Where(a => a.NeedId == need.Id && a.Status == AssignmentStatus.Active)
            .Select(a => a.Id).ToListAsync(ct);
        await SpnRules.LockAsync(db, "NeedAssignments", live, ct);
        foreach (NeedAssignment assignment in await db.NeedAssignments.Where(a => live.Contains(a.Id)).ToListAsync(ct))
        {
            if (assignment.Status != AssignmentStatus.Active)
            {
                continue;
            }

            Result done = assignment.End(on, reason);
            if (done.IsFailure)
            {
                return done;
            }

            SpnRules.Record(db, SpnSubject.Assignment, assignment.Id, assignment.SponsorshipId, assignment.FamilyId, "ended",
                $"انتهى التخصيص بانتهاء الاحتياج: {reason.Trim()}", employeeId, timeProvider);
        }

        string word = need.Status == SponsorNeedStatus.Cancelled ? "أُلغي الاحتياج" : "انتهى الاحتياج";
        SpnRules.Record(db, SpnSubject.Need, need.Id, null, need.FamilyId, "ended", $"{word}: {reason.Trim()}", employeeId, timeProvider);
        return Result.Success();
    }

    /// <summary>A family that becomes Inactive: every live need of it ends on that day (its assignment with it) - nothing is
    /// deleted. Needs are locked in id order before any is read.</summary>
    public static async Task<Result> EndFamilyAsync(
        BeneficiariesDbContext db, Guid familyId, DateOnly on, string reason, Guid employeeId, TimeProvider timeProvider, CancellationToken ct)
    {
        SponsorNeedStatus[] live = [SponsorNeedStatus.Draft, SponsorNeedStatus.PendingApproval, SponsorNeedStatus.Approved, SponsorNeedStatus.Sponsored];
        List<Guid> ids = await db.SponsorNeeds.Where(n => n.FamilyId == familyId && live.Contains(n.Status))
            .OrderBy(n => n.Id).Select(n => n.Id).ToListAsync(ct);
        if (ids.Count == 0)
        {
            return Result.Success();
        }

        await SpnRules.LockAsync(db, "SponsorNeeds", ids, ct);
        foreach (SponsorNeed need in await db.SponsorNeeds.Where(n => ids.Contains(n.Id)).OrderBy(n => n.Id).ToListAsync(ct))
        {
            if (!live.Contains(need.Status))
            {
                continue;
            }

            Result ended = await EndNeedAsync(db, need, on, reason, employeeId, timeProvider, ct);
            if (ended.IsFailure)
            {
                return ended;
            }
        }

        return Result.Success();
    }

    /// <summary>Ends one live assignment; its need goes back to Approved. The caller locked the assignment.</summary>
    public static async Task<Result> EndAssignmentAsync(
        BeneficiariesDbContext db, NeedAssignment assignment, DateOnly on, string reason, Guid employeeId, TimeProvider timeProvider,
        CancellationToken ct)
    {
        await SpnRules.LockAsync(db, "SponsorNeeds", [assignment.NeedId], ct);
        Result ended = assignment.End(on, reason);
        if (ended.IsFailure)
        {
            return ended;
        }

        SponsorNeed? need = await db.SponsorNeeds.FirstOrDefaultAsync(n => n.Id == assignment.NeedId, ct);
        need?.MarkSponsored(false);
        SpnRules.Record(db, SpnSubject.Assignment, assignment.Id, assignment.SponsorshipId, assignment.FamilyId, "ended",
            $"انتهى التخصيص: {reason.Trim()}", employeeId, timeProvider);
        return Result.Success();
    }

    /// <summary>Ends a sponsor's part; his live assignments go to the pool (no responsible sponsor).</summary>
    public static async Task<Result> EndMemberAsync(
        BeneficiariesDbContext db, SponsorshipMember member, DateOnly on, string reason, Guid employeeId, TimeProvider timeProvider,
        CancellationToken ct)
    {
        Result ended = member.End(on, reason);
        if (ended.IsFailure)
        {
            return ended;
        }

        List<Guid> his = await db.NeedAssignments.Where(a => a.MemberId == member.Id && a.Status == AssignmentStatus.Active)
            .Select(a => a.Id).ToListAsync(ct);
        await SpnRules.LockAsync(db, "NeedAssignments", his, ct);
        foreach (NeedAssignment assignment in await db.NeedAssignments.Where(a => his.Contains(a.Id)).ToListAsync(ct))
        {
            if (assignment.Status == AssignmentStatus.Active && assignment.Reassign(null).IsSuccess)
            {
                SpnRules.Record(db, SpnSubject.Assignment, assignment.Id, assignment.SponsorshipId, assignment.FamilyId, "reassigned",
                    "انتقل الاحتياج إلى رصيد الدفعة بخروج الكفيل", employeeId, timeProvider);
            }
        }

        SpnRules.Record(db, SpnSubject.Sponsorship, member.SponsorshipId, member.SponsorshipId, null, "member-ended",
            $"خرج كفيل: {reason.Trim()}", employeeId, timeProvider);
        return Result.Success();
    }

    /// <summary>Closes a sponsorship: every live member and assignment ends on the same day. The caller locked the sponsorship.</summary>
    public static async Task<Result> CloseAsync(
        BeneficiariesDbContext db, Sponsorship sponsorship, DateOnly on, string reason, Guid employeeId, TimeProvider timeProvider,
        CancellationToken ct)
    {
        bool openOrders = await db.DisbursementOrders.AnyAsync(
            o => o.SponsorshipId == sponsorship.Id && (o.Status == OrderStatus.Prepared || o.Status == OrderStatus.Approved || o.Status == OrderStatus.Executed),
            ct);
        if (openOrders)
        {
            return SponsorErrors.HasOpenOrders;
        }

        Result closed = sponsorship.Close(on, reason);
        if (closed.IsFailure)
        {
            return closed;
        }

        List<Guid> memberIds = await db.SponsorshipMembers.Where(m => m.SponsorshipId == sponsorship.Id && m.Status == MemberStatus.Active)
            .Select(m => m.Id).ToListAsync(ct);
        await SpnRules.LockAsync(db, "SponsorshipMembers", memberIds, ct);
        var live = await db.NeedAssignments.Where(a => a.SponsorshipId == sponsorship.Id && a.Status == AssignmentStatus.Active)
            .Select(a => new { a.Id, a.NeedId }).ToListAsync(ct);
        await SpnRules.LockAsync(db, "SponsorNeeds", [.. live.Select(a => a.NeedId)], ct);
        await SpnRules.LockAsync(db, "NeedAssignments", [.. live.Select(a => a.Id)], ct);

        foreach (SponsorshipMember member in await db.SponsorshipMembers.Where(m => memberIds.Contains(m.Id)).ToListAsync(ct))
        {
            member.End(on, reason);
        }

        Guid[] liveIds = [.. live.Select(a => a.Id)];
        Guid[] needIds = [.. live.Select(a => a.NeedId)];
        Dictionary<Guid, SponsorNeed> needs = await db.SponsorNeeds.Where(n => needIds.Contains(n.Id)).ToDictionaryAsync(n => n.Id, ct);
        foreach (NeedAssignment assignment in await db.NeedAssignments.Where(a => liveIds.Contains(a.Id)).ToListAsync(ct))
        {
            if (assignment.End(on, reason).IsSuccess)
            {
                needs.GetValueOrDefault(assignment.NeedId)?.MarkSponsored(false);
            }
        }

        SpnRules.Record(db, SpnSubject.Sponsorship, sponsorship.Id, sponsorship.Id, null, "closed",
            $"أُغلقت الكفالة: {reason.Trim()}", employeeId, timeProvider);
        return Result.Success();
    }
}
