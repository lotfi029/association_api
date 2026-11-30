using Beneficiaries.Contracts;
using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Finance.Contracts.Events;
using Finance.Domain.Sponsorships;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.IntegrationEvents;

/// <summary>
/// FAM-A4 (plan §4.4/§4.5, FAM-A0 R3): a family restructure in Beneficiaries moves the sponsorships that follow it. One
/// rule, one place (<see cref="FamilySponsorshipRetarget"/>): every candidate is locked <c>FOR UPDATE</c> in id order
/// (the sponsorship row - nothing else Finance holds is taken, so the global order document → sponsorship → installments →
/// accounts is kept), then
/// <list type="bullet">
/// <item><b>Applied</b> - Draft / Active / Suspended AND still on the event's source family: <c>FamilyId</c> → the
/// target, and a history row;</item>
/// <item><b>Skipped</b> (a history row, nothing changed) - Completed / Cancelled (paid history stays where it was paid), or
/// already on another family (R3: a late event never pulls a sponsorship back).</item>
/// </list>
/// An applied move lands on the target's SURVIVING family (<see cref="IFamilyDirectory.ResolveSurvivingFamilyAsync"/>):
/// processed after the target was itself merged, it still ends on the merge's target, never on the inactive family.
/// <b>Never throws for a business reason</b> (the outbox retries a thrown handler forever, K0). <b>Idempotent twice over</b>:
/// the inbox dedupes the event id, and an existing <c>(SponsorshipId, SourceEventId)</c> history row makes a replay a no-op
/// (the unique index is the backstop). Runs inside <c>InboxDedupeDecorator</c>'s transaction.
/// <para><b>AMS0002-exempt, per-method</b>: a system-authored reaction to a Beneficiaries event - no caller to scope by,
/// every fund by design (the <c>VendorReceiptConfirmedHandler</c> precedent). Listed in CLAUDE.md.</para>
/// </summary>
internal static class FamilySponsorshipRetarget
{
#pragma warning disable AMS0002 // system-authored reaction to a Beneficiaries event - see class doc comment
    public static async Task ApplyAsync(
        FinanceDbContext db, IFamilyDirectory directory, Guid sourceEventId, SponsorshipEventKind kind, Guid fromFamilyId, Guid toFamilyId,
        IReadOnlyList<Guid>? memberIds, DateTime atUtc, CancellationToken ct)
    {
        Guid[] members = [.. memberIds ?? []];
        await MoveEnrollmentsAsync(db, directory, kind, fromFamilyId, toFamilyId, members, ct);
        Guid[] candidateIds = kind == SponsorshipEventKind.MemberMoved
            ? await db.Sponsorships.Where(s => s.BeneficiaryId != null && members.Contains(s.BeneficiaryId.Value)).Select(s => s.Id).ToArrayAsync(ct)
            : await db.Sponsorships.Where(s => s.FamilyId == fromFamilyId).Select(s => s.Id).ToArrayAsync(ct);
        if (candidateIds.Length == 0)
        {
            return;
        }

        HashSet<Guid> done = [.. await db.SponsorshipEvents
            .Where(e => e.SourceEventId == sourceEventId && candidateIds.Contains(e.SponsorshipId)).Select(e => e.SponsorshipId).ToListAsync(ct)];
        Guid[] todo = [.. candidateIds.Where(id => !done.Contains(id)).Order()];
        if (todo.Length == 0)
        {
            return;
        }

        // R3: the target may have been merged since (events processed out of order) - land on the surviving family.
        Guid target = await directory.ResolveSurvivingFamilyAsync(toFamilyId, ct);
        await db.Database.SqlQuery<Guid>(
            $"SELECT \"Id\" AS \"Value\" FROM fin.\"Sponsorships\" WHERE \"Id\" = ANY({todo}) ORDER BY \"Id\" FOR UPDATE").ToListAsync(ct);
        List<Sponsorship> rows = await db.Sponsorships.Where(s => todo.Contains(s.Id)).OrderBy(s => s.Id).ToListAsync(ct);
        foreach (Sponsorship s in rows)
        {
            Guid before = s.FamilyId;
            string? skipped = !Sponsorship.CanRetarget(s.Status) ? "كفالة منتهية أو ملغاة — تبقى على أسرتها"
                : before != fromFamilyId ? "الكفالة على أسرة أخرى بالفعل — لم تُنقل"
                : null;
            if (skipped is null)
            {
                s.Retarget(target).ThrowIfFailed();
            }

            db.SponsorshipEvents.Add(SponsorshipEvent.Record(
                s.Id, sourceEventId, kind, before, skipped is null ? target : before, s.BeneficiaryId,
                skipped is null ? SponsorshipEventOutcome.Applied : SponsorshipEventOutcome.Skipped, skipped, atUtc));
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>SE-1: program enrollments follow the family the same way - a moved person's enrollment goes with them, a merged
    /// family's live enrollments go to the surviving family. Only rows still on the source family move (a replay moves none).</summary>
    private static async Task MoveEnrollmentsAsync(
        FinanceDbContext db, IFamilyDirectory directory, SponsorshipEventKind kind, Guid fromFamilyId, Guid toFamilyId, Guid[] members, CancellationToken ct)
    {
        IQueryable<Domain.Programs.ProgramEnrollment> q = db.ProgramEnrollments
            .Where(e => e.FamilyId == fromFamilyId && e.Status != Domain.Programs.EnrollmentStatus.Exited);
        q = kind == SponsorshipEventKind.MemberMoved
            ? q.Where(e => e.BeneficiaryId != null && members.Contains(e.BeneficiaryId.Value))
            : q;
        List<Domain.Programs.ProgramEnrollment> rows = await q.OrderBy(e => e.Id).ToListAsync(ct);
        if (rows.Count == 0)
        {
            return;
        }

        Guid target = await directory.ResolveSurvivingFamilyAsync(toFamilyId, ct);
        foreach (Domain.Programs.ProgramEnrollment e in rows)
        {
            e.MoveToFamily(target);
        }

        await db.SaveChangesAsync(ct);
    }
#pragma warning restore AMS0002
}

internal sealed class FamilyMembersMovedHandler(FinanceDbContext db, IFamilyDirectory directory) : IIntegrationEventHandler<FamilyMembersMoved>
{
    public Task HandleAsync(FamilyMembersMoved @event, CancellationToken ct) =>
        FamilySponsorshipRetarget.ApplyAsync(
            db, directory, @event.FamilyEventId, SponsorshipEventKind.MemberMoved, @event.FromFamilyId, @event.ToFamilyId, @event.MemberIds,
            @event.OccurredAtUtc.UtcDateTime, ct);
}

internal sealed class FamilyMergedHandler(FinanceDbContext db, IFamilyDirectory directory) : IIntegrationEventHandler<FamilyMerged>
{
    public Task HandleAsync(FamilyMerged @event, CancellationToken ct) =>
        FamilySponsorshipRetarget.ApplyAsync(
            db, directory, @event.FamilyEventId, SponsorshipEventKind.FamilyMerged, @event.FromFamilyId, @event.IntoFamilyId, null,
            @event.OccurredAtUtc.UtcDateTime, ct);
}
