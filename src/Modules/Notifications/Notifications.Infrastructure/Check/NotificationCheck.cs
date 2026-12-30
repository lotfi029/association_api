using BuildingBlocks;
using BuildingBlocks.Persistence;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Notifications.Contracts.Waiting;
using Notifications.Domain;

namespace Notifications.Infrastructure.Check;

/// <summary>One run of the check: asks every module what waits now, compares it with what was told, and writes the difference in one
/// transaction. One run at a time, by a lock the whole database shares.</summary>
internal sealed class NotificationCheck(
    NotificationsDbContext db,
    IEnumerable<IWaitingSource> sources,
    IEmployeeAccessReader access,
    DailyDeletion deletion,
    TimeProvider timeProvider,
    IOptions<NotificationOptions> options,
    ILogger<NotificationCheck> logger)
{
    private const long LockKey = 0x4E5446; // "NTF"

    /// <summary>Null when it ran; else how long to wait before asking again, because another run is on or the last one was less than
    /// <see cref="NotificationOptions.CheckGapSeconds"/> ago.</summary>
    public async Task<TimeSpan?> RunAsync(CancellationToken ct)
    {
        var gap = TimeSpan.FromSeconds(options.Value.CheckGapSeconds);
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        if (!await AdvisoryLock.TryAcquireXactAsync(db, LockKey, ct))
        {
            return gap;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        CheckState? state = await db.CheckState.SingleOrDefaultAsync(ct);
        if (state is not null && now - state.LastRunAtUtc is var since && since >= TimeSpan.Zero && since < gap)
        {
            return gap - since;
        }

        if (state is null)
        {
            state = new CheckState();
            db.CheckState.Add(state);
        }

        state.Ran(now);

        DateTime localNow = OrganizationCalendar.ToLocalTime(now);
        Dictionary<int, Morning> mornings = await db.Mornings.ToDictionaryAsync(m => m.Kind, ct);
        bool IsDue(int kind) => Morning.IsDue(mornings.GetValueOrDefault(kind)?.ToldOn, localNow, options.Value.MorningHour);
        IReadOnlyList<Answer> answers = await AskAsync(IsDue, ct);
        DateTimeOffset reopensAfter = now - Comparison.ReopensWithin;
        List<Matter> known = await db.Matters.Where(m => m.SolvedAtUtc == null || m.SolvedAtUtc > reopensAfter).ToListAsync(ct);
        List<Receiver> receivers =
        [
            .. (await access.GetAllAsync(ct)).Where(options.Value.IsOpenFor).Select(p => new Receiver(p.EmployeeId, p.Permissions)),
        ];

        Guid[] moving = [.. Comparison.Moving(known, answers, now).Select(m => m.Matter.Id)];
        List<Notification> earlier = moving.Length == 0
            ? []
            : await db.Notifications.Include(n => n.Matters).Where(n => n.Matters.Any(l => moving.Contains(l.MatterId))).ToListAsync(ct);

        HashSet<(Guid, int)> turnedOff = [.. (await db.KindsOff.Select(k => new { k.EmployeeId, k.Kind }).ToListAsync(ct)).Select(k => (k.EmployeeId, k.Kind))];
        Changes changes = Comparison.Compare(known, answers, receivers, now, earlier, turnedOff);
        foreach (Matter matter in changes.Solved)
        {
            matter.Solve(now);
        }

        foreach ((Matter matter, Stage stage) in changes.Moved)
        {
            matter.MoveTo(stage);
        }

        db.RemoveRange(changes.Left);
        db.Notifications.RemoveRange(changes.Emptied);
        // First, because a record with another date has its old matter solved and a new one opened, and only one may be open.
        await db.SaveChangesAsync(ct);

        foreach (Matter matter in changes.Reopened)
        {
            matter.Reopen();
        }

        db.Matters.AddRange(changes.Opened);
        db.Notifications.AddRange(changes.Sent);

        // Only the kinds that were answered: one that failed has its morning at the next check that succeeds.
        var today = DateOnly.FromDateTime(localNow);
        foreach (int kind in answers.SelectMany(a => a.Kinds).Intersect(sources.Where(s => s.IsMorning).SelectMany(s => s.Kinds)).Where(IsDue))
        {
            if (mornings.TryGetValue(kind, out Morning? morning))
            {
                morning.Told(today);
            }
            else
            {
                db.Mornings.Add(new Morning(kind, today));
            }
        }

        await deletion.RunAsync(state, now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return null;
    }

    private async Task<IReadOnlyList<Answer>> AskAsync(Func<int, bool> isDue, CancellationToken ct)
    {
        List<Answer> answers = [];
        foreach (IWaitingSource source in sources)
        {
            try
            {
                IReadOnlyList<WaitingRecord> records = await source.GetAsync(ct);
                answers.Add(new Answer(
                    source.Kinds,
                    [.. records.Select(r => new WaitingNow(r.Kind, r.RecordId, r.NameAr, r.AnyOf, r.Date, (Stage)r.Stage, r.Days))],
                    Quiet: source.IsMorning ? [.. source.Kinds.Where(kind => !isDue(kind))] : null));
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError(ex, "What waits in {Source} was not answered; its kinds {Kinds} stay as they are", source.GetType().Name, source.Kinds);
            }
        }

        return answers;
    }
}
