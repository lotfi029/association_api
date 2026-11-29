using BuildingBlocks;
using Finance.Contracts;
using Finance.Domain.Errors;
using Finance.Domain.Programs;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Programs;

/// <summary>SE-1: the rules every program handler shares. One place for "what a commitment owes this month", the target
/// check and the history row.</summary>
internal static class ProgramRules
{
    /// <summary>The program, in the caller's funds (404 otherwise).</summary>
    public static async Task<Result<SupportProgram>> LoadAsync(FinanceDbContext db, IFundContext fundContext, Guid id, CancellationToken ct)
    {
        SupportProgram? program = await db.Programs.ApplyFundScope(fundContext).FirstOrDefaultAsync(p => p.Id == id, ct);
        return program is null ? Result.Failure<SupportProgram>(ProgramErrors.NotFound) : Result.Success(program);
    }

    /// <summary>Takes the program row <c>FOR UPDATE</c> before any tracked read of it (the R10 lesson): every enrollment,
    /// commitment and status write on one program queues here, so the target check and the close check can't race.</summary>
    public static async Task LockAsync(FinanceDbContext db, Guid id, CancellationToken ct) =>
        await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"Programs\" WHERE \"Id\" = {id} FOR UPDATE").ToListAsync(ct);

    /// <summary>Lock, then load an open program in the caller's funds.</summary>
    public static async Task<Result<SupportProgram>> LockOpenAsync(FinanceDbContext db, IFundContext fundContext, Guid id, CancellationToken ct)
    {
        await LockAsync(db, id, ct);
        return await LoadOpenAsync(db, fundContext, id, ct);
    }

    /// <summary>A write needs a program that isn't closed.</summary>
    public static async Task<Result<SupportProgram>> LoadOpenAsync(FinanceDbContext db, IFundContext fundContext, Guid id, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await LoadAsync(db, fundContext, id, ct);
        return loaded.IsSuccess && loaded.Value!.IsClosed ? Result.Failure<SupportProgram>(ProgramErrors.Closed) : loaded;
    }

    /// <summary>What a commitment owes in <paramref name="month"/>: 0 unless Active and inside its months; Fixed = its monthly
    /// amount; PerBeneficiary = the amount × the sum of its live shares ÷ 100.</summary>
    public static decimal Required(ProgramSponsor s, decimal liveSharePercent, DateOnly month)
    {
        DateOnly m = ProgramSponsor.MonthOf(month);
        if (s.Status != CommitmentStatus.Active || m < s.StartMonth || s.EndMonth is DateOnly end && m > end)
        {
            return 0m;
        }

        return s.Kind == CommitmentKind.Fixed ? s.MonthlyAmount : decimal.Round(s.MonthlyAmount * liveSharePercent / 100m, 2);
    }

    public static void Record(FinanceDbContext db, Guid programId, ProgramEventKind kind, Guid? subjectId, string? note, Guid? by, TimeProvider clock) =>
        db.ProgramEvents.Add(ProgramEvent.Record(programId, kind, subjectId, note, by, clock.GetUtcNow().UtcDateTime));

    public static Guid? UserId(ICurrentUser user) => Guid.TryParse(user.UserId, out Guid id) ? id : null;

    public static DateOnly Today(TimeProvider clock) => OrganizationCalendar.Today(clock);

    /// <summary>True when the program's live (Active or Paused) families reach its target - a new enrollment then waits.</summary>
    public static async Task<bool> IsFullAsync(FinanceDbContext db, IFundContext fundContext, SupportProgram program, CancellationToken ct)
    {
        if (program.TargetFamilies is not int target)
        {
            return false;
        }

        int families = await db.ProgramEnrollments.ApplyFundScope(db, fundContext)
            .Where(e => e.ProgramId == program.Id && (e.Status == EnrollmentStatus.Active || e.Status == EnrollmentStatus.Paused))
            .Select(e => e.FamilyId).Distinct().CountAsync(ct);
        return families >= target;
    }

    /// <summary>The live shares per commitment of one program (commitment id → Σ percent, and how many enrollments).</summary>
    public static async Task<Dictionary<Guid, (decimal Percent, int Count)>> LiveSharesAsync(
        FinanceDbContext db, IFundContext fundContext, IReadOnlyCollection<Guid> programIds, CancellationToken ct)
    {
        var rows = await (
            from sh in db.EnrollmentShares
            join e in db.ProgramEnrollments.ApplyFundScope(db, fundContext) on sh.EnrollmentId equals e.Id
            where sh.IsActive && e.Status != EnrollmentStatus.Exited && e.Status != EnrollmentStatus.Waiting && programIds.Contains(e.ProgramId)
            group sh by sh.ProgramSponsorId into g
            select new { Id = g.Key, Percent = g.Sum(x => x.Percent), Count = g.Count() }).ToListAsync(ct);
        return rows.ToDictionary(r => r.Id, r => (r.Percent, r.Count));
    }

    /// <summary>Counts and this month's committed total per program, set-based.</summary>
    public static async Task<Dictionary<Guid, ProgramFigures>> FiguresAsync(
        FinanceDbContext db, IFundContext fundContext, IReadOnlyCollection<Guid> programIds, DateOnly month, CancellationToken ct)
    {
        var enrollments = await db.ProgramEnrollments.ApplyFundScope(db, fundContext)
            .Where(e => programIds.Contains(e.ProgramId))
            .GroupBy(e => new { e.ProgramId, e.Status })
            .Select(g => new { g.Key.ProgramId, g.Key.Status, Count = g.Count() }).ToListAsync(ct);
        List<ProgramSponsor> sponsors = await db.ProgramSponsors.ApplyFundScope(db, fundContext).AsNoTracking()
            .Where(s => programIds.Contains(s.ProgramId) && s.Status != CommitmentStatus.Ended).ToListAsync(ct);
        Dictionary<Guid, (decimal Percent, int Count)> shares = await LiveSharesAsync(db, fundContext, programIds, ct);

        return programIds.ToDictionary(id => id, id => new ProgramFigures(
            enrollments.Where(e => e.ProgramId == id && e.Status == EnrollmentStatus.Active).Sum(e => e.Count),
            enrollments.Where(e => e.ProgramId == id && e.Status == EnrollmentStatus.Waiting).Sum(e => e.Count),
            sponsors.Count(s => s.ProgramId == id && s.Status == CommitmentStatus.Active),
            sponsors.Where(s => s.ProgramId == id)
                .Sum(s => Required(s, shares.TryGetValue(s.Id, out (decimal Percent, int Count) v) ? v.Percent : 0m, month))));
    }
}

internal sealed record ProgramFigures(int ActiveEnrollments, int WaitingEnrollments, int ActiveSponsors, decimal MonthlyCommitted);
