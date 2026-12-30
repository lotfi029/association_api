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

        IReadOnlyList<Answer> answers = await AskAsync(ct);
        DateTimeOffset reopensAfter = now - Comparison.ReopensWithin;
        List<Matter> known = await db.Matters.Where(m => m.SolvedAtUtc == null || m.SolvedAtUtc > reopensAfter).ToListAsync(ct);
        List<Receiver> receivers =
        [
            .. (await access.GetAllAsync(ct)).Where(options.Value.IsOpenFor).Select(p => new Receiver(p.EmployeeId, p.Permissions)),
        ];

        Changes changes = Comparison.Compare(known, answers, receivers, now);
        foreach (Matter matter in changes.Solved)
        {
            matter.Solve(now);
        }

        foreach (Matter matter in changes.Reopened)
        {
            matter.Reopen();
        }

        db.Matters.AddRange(changes.Opened);
        db.Notifications.AddRange(changes.Sent);
        await deletion.RunAsync(state, now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return null;
    }

    private async Task<IReadOnlyList<Answer>> AskAsync(CancellationToken ct)
    {
        List<Answer> answers = [];
        foreach (IWaitingSource source in sources)
        {
            try
            {
                IReadOnlyList<WaitingRecord> records = await source.GetAsync(ct);
                answers.Add(new Answer(source.Kinds, [.. records.Select(r => new WaitingNow(r.Kind, r.RecordId, r.NameAr, r.AnyOf))]));
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError(ex, "What waits in {Source} was not answered; its kinds {Kinds} stay as they are", source.GetType().Name, source.Kinds);
            }
        }

        return answers;
    }
}
