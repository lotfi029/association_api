using BuildingBlocks;
using BuildingBlocks.Persistence;
using Finance.Domain.Enums;
using Finance.Domain.Funds;
using Finance.Domain.Programs;
using Finance.Domain.Sponsorships;
using Finance.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Programs;

/// <summary>
/// SE-1: keeps a monthly sponsorship (Model 2) and its linked program rows equal - the sponsorship stays the source of truth.
/// The first sync puts it into its fund's default program (created on demand, «البرنامج العام - &lt;الصندوق&gt;») as a
/// PerBeneficiary, earmarked commitment with one enrollment and a 100 % share - exactly what the <c>SEPrograms</c> migration
/// did for the sponsorships that existed then. Later syncs follow its amount, months, status, beneficiary and family.
/// Called after every monthly sponsorship write, in the same transaction, after the sponsorship's own save.
/// </summary>
internal static class ProgramLinks
{
    private const long NamespaceTag = 0x5047; // "PG": one default program per fund

#pragma warning disable AMS0002 // The caller already loaded this sponsorship through its fund scope; the linked rows belong to it.
    public static async Task SyncAsync(FinanceDbContext db, Sponsorship sponsorship, DateOnly today, Guid? by, TimeProvider clock, CancellationToken ct)
    {
        if (sponsorship.Model != SponsorshipModel.Monthly)
        {
            return;
        }

        ProgramSponsor? commitment = await db.ProgramSponsors.FirstOrDefaultAsync(s => s.SponsorshipId == sponsorship.Id, ct);
        ProgramEnrollment? enrollment = await db.ProgramEnrollments.FirstOrDefaultAsync(e => e.SponsorshipId == sponsorship.Id, ct);

        decimal monthly = sponsorship.MonthlyAmount ?? sponsorship.Amount;
        DateOnly start = sponsorship.StartMonth ?? sponsorship.StartDate;
        DateOnly? end = sponsorship.EndMonth ?? sponsorship.EndDate;
        CommitmentStatus commitmentStatus = CommitmentOf(sponsorship.Status);
        EnrollmentStatus enrollmentStatus = EnrollmentOf(sponsorship.Status);

        if (commitment is not null && enrollment is not null)
        {
            commitment.FollowSponsorship(monthly, start, end, commitmentStatus);
            enrollment.FollowSponsorship(enrollmentStatus, today, sponsorship.BeneficiaryId);
            if (enrollment.FamilyId != sponsorship.FamilyId)
            {
                enrollment.MoveToFamily(sponsorship.FamilyId);
            }

            if (enrollmentStatus == EnrollmentStatus.Exited)
            {
                await RetireSharesAsync(db, enrollment.Id, ct);
            }

            await db.SaveChangesAsync(ct);
            return;
        }

        SupportProgram program = await DefaultProgramAsync(db, sponsorship.FundId, start, by, clock, ct);

        if (commitment is null)
        {
            commitment = ProgramSponsor.Create(program.Id, sponsorship.SponsorSupplierId, CommitmentKind.PerBeneficiary, monthly, start, end,
                true, sponsorship.Id, null).AddTo(db.ProgramSponsors).ValueOrThrow();
            commitment.FollowSponsorship(monthly, start, end, commitmentStatus);
        }

        if (enrollment is null)
        {
            enrollment = ProgramEnrollment.Create(program.Id, sponsorship.FamilyId, sponsorship.BeneficiaryId, sponsorship.NeedLineId,
                enrollmentStatus == EnrollmentStatus.Waiting, today, sponsorship.Id, null).AddTo(db.ProgramEnrollments).ValueOrThrow();
            enrollment.FollowSponsorship(enrollmentStatus, today, sponsorship.BeneficiaryId);
            EnrollmentShare.Create(enrollment.Id, commitment.Id, 100m).AddTo(db.EnrollmentShares).ValueOrThrow();
            ProgramRules.Record(db, program.Id, ProgramEventKind.Migrated, enrollment.Id, sponsorship.Number, by, clock);
        }

        await db.SaveChangesAsync(ct);
    }

    private static async Task<SupportProgram> DefaultProgramAsync(FinanceDbContext db, Guid fundId, DateOnly start, Guid? by, TimeProvider clock, CancellationToken ct)
    {
        await AdvisoryLock.AcquireXactAsync(db, [KeyFor(fundId)], ct);
        SupportProgram? program = await db.Programs.FirstOrDefaultAsync(p => p.FundId == fundId && p.IsDefault && p.Status != ProgramStatus.Closed, ct);
        if (program is not null)
        {
            return program;
        }

        Fund fund = await db.Funds.FirstAsync(f => f.Id == fundId, ct);
        string number = await DocumentNumbering.NextAsync(db, "prg", "PRG", ct);
        program = SupportProgram.Create(number, "البرنامج العام - " + fund.NameAr, null, fundId, ProgramSponsor.MonthOf(start), null,
            true, false, false, 7, null, null, null, null, null, true, null, by ?? Guid.Empty).AddTo(db.Programs).ValueOrThrow();
        program.Activate(clock.GetUtcNow().UtcDateTime).ThrowIfFailed();
        ProgramRules.Record(db, program.Id, ProgramEventKind.Created, null, null, by, clock);
        return program;
    }

    private static async Task RetireSharesAsync(FinanceDbContext db, Guid enrollmentId, CancellationToken ct)
    {
        foreach (EnrollmentShare share in await db.EnrollmentShares.Where(x => x.EnrollmentId == enrollmentId && x.IsActive).ToListAsync(ct))
        {
            share.Retire();
        }
    }
#pragma warning restore AMS0002

    internal static CommitmentStatus CommitmentOf(SponsorshipStatus s) => s switch
    {
        SponsorshipStatus.Suspended => CommitmentStatus.Paused,
        SponsorshipStatus.Completed or SponsorshipStatus.Cancelled => CommitmentStatus.Ended,
        _ => CommitmentStatus.Active,
    };

    internal static EnrollmentStatus EnrollmentOf(SponsorshipStatus s) => s switch
    {
        SponsorshipStatus.Draft => EnrollmentStatus.Waiting,
        SponsorshipStatus.Suspended => EnrollmentStatus.Paused,
        SponsorshipStatus.Completed or SponsorshipStatus.Cancelled => EnrollmentStatus.Exited,
        _ => EnrollmentStatus.Active,
    };

    private static long KeyFor(Guid fundId)
    {
        Span<byte> bytes = stackalloc byte[16];
        fundId.TryWriteBytes(bytes);
        long tail = 0;
        for (int i = 10; i < 16; i++)
        {
            tail = (tail << 8) | bytes[i];
        }

        return (NamespaceTag << 48) | tail;
    }
}
