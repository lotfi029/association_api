using BuildingBlocks;
using BuildingBlocks.Persistence;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Notifications.Contracts.Waiting;
using Notifications.Domain;
using Notifications.Infrastructure.Pushing;
using Notifications.Infrastructure.Receivers;

namespace Notifications.Infrastructure.Check;

/// <summary>One run of the check: asks every module what waits now, compares it with what was told, and writes the difference in one
/// transaction. One run at a time, by a lock the whole database shares.</summary>
internal sealed class NotificationCheck(
    NotificationsDbContext db,
    IEnumerable<IWaitingSource> sources,
    IEmployeeAccessReader access,
    PeopleReach reach,
    IKindRules kinds,
    DailyDeletion deletion,
    PushQueue pushes,
    PushSignal pushSignal,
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
            state = new CheckState(options.Value.OpenForAll);
            db.CheckState.Add(state);
        }

        DateTimeOffset lastCheckAt = state.LastRunAtUtc;
        state.Ran(now);
        long began = timeProvider.GetTimestamp();
        long phase = began;

        DateTime localNow = OrganizationCalendar.ToLocalTime(now);
        state.Open(options.Value.OpenForAll, sources.SelectMany(s => s.Kinds).Except(kinds.OnlyInform), localNow, options.Value.MorningHour);
        int[] catchUp = state.CatchUpDue(localNow, options.Value.MorningHour);
        Dictionary<int, Morning> mornings = await db.Mornings.ToDictionaryAsync(m => m.Kind, ct);
        bool IsDue(int kind) => Morning.IsDue(mornings.GetValueOrDefault(kind)?.ToldOn, localNow, options.Value.MorningHour);
        HashSet<int> started = [.. await db.KindStarts.Select(s => s.Kind).ToListAsync(ct)];
        List<Answer> answers = await AskAsync(IsDue, started, catchUp, ct);
        Took("asking the modules", ref phase);
        DateTimeOffset reopensAfter = now - Comparison.ReopensWithin;
        List<Matter> known = await db.Matters
            .Where(m => m.SolvedAtUtc == null || m.SolvedAtUtc > reopensAfter && !kinds.AlwaysNew.Contains(m.Kind)).ToListAsync(ct);
        Took("reading what was told", ref phase);
        List<EmployeeAccess> people = [.. (await access.GetAllAsync(ct)).Where(options.Value.IsOpenFor)];
        IReadOnlyDictionary<Guid, Reached> funds =
            await ReachAsync(answers, who => who.FundId is not null || who.AllFunds, "funds", () => reach.FundsAsync(people, ct), ct);
        IReadOnlyDictionary<Guid, Reached> departments =
            await ReachAsync(answers, who => who.DepartmentId is not null, "departments", () => reach.DepartmentsAsync(people, ct), ct);
        List<Receiver> receivers =
        [
            .. people.Select(p => new Receiver(p.EmployeeId, p.Permissions)
            {
                Funds = funds.GetValueOrDefault(p.EmployeeId, Reached.Nothing),
                Departments = departments.GetValueOrDefault(p.EmployeeId, Reached.Nothing),
            }),
        ];
        Took("reading who may act", ref phase);

        Guid[] toldNow = [.. Comparison.Moving(known, answers, now).Select(m => m.Matter.Id).Union(Comparison.CatchingUp(known, answers, now).Select(m => m.Id))];
        List<Notification> earlier = toldNow.Length == 0
            ? []
            : await db.Notifications.Include(n => n.Matters).Where(n => n.Matters.Any(l => toldNow.Contains(l.MatterId))).ToListAsync(ct);

        HashSet<(Guid, int)> turnedOff = [.. (await db.KindsOff.Select(k => new { k.EmployeeId, k.Kind }).ToListAsync(ct)).Select(k => (k.EmployeeId, k.Kind))];
        Changes changes = Comparison.Compare(known, answers, receivers, now, earlier, kinds.OneEach, turnedOff);
        Took("comparing", ref phase);
        foreach (Matter matter in changes.Solved)
        {
            matter.Solve(now);
        }

        foreach ((Matter matter, Stage stage) in changes.Moved)
        {
            matter.MoveTo(stage);
        }

        foreach ((Matter matter, WhoMayAct who) in changes.Reassigned)
        {
            matter.Reassign(who);
        }

        foreach (Matter matter in changes.NewPeopleTold)
        {
            matter.NewPeopleAreTold();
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
        bool arePushed = await pushes.AddAsync(changes.Sent, now, lastCheckAt, ct);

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

        state.CaughtUp(answers.SelectMany(a => a.CatchUp ?? []));
        db.KindStarts.AddRange(answers.SelectMany(a => a.History ?? []).Select(kind => new KindStart(kind, now)));

        await deletion.RunAsync(state, now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        if (arePushed)
        {
            pushSignal.Nudge();
        }

        Took("writing", ref phase);
        Took("the whole check", ref began);
        return null;
    }

    /// <summary>How long a part of the check took, and starts the next. Read by <c>scripts/kproof/ntf-year/measure.mjs</c>, which also counts the
    /// SQL commands between two of these lines.</summary>
    private void Took(string part, ref long since)
    {
        logger.LogDebug("Notification check: {Part} took {Milliseconds} ms", part, (int)timeProvider.GetElapsedTime(since).TotalMilliseconds);
        since = timeProvider.GetTimestamp();
    }

    /// <summary>What people reach, asked only when a record is told by it. When it is not answered, the answers that need it count as
    /// failed: a record that is told to nobody now is news to nobody later.</summary>
    private async Task<IReadOnlyDictionary<Guid, Reached>> ReachAsync(
        List<Answer> answers, Func<WhoMayAct, bool> needsIt, string what, Func<Task<IReadOnlyDictionary<Guid, Reached>>> ask, CancellationToken ct)
    {
        if (answers.Exists(a => a.Records.Any(r => needsIt(r.Who))))
        {
            try
            {
                return await ask();
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                int[] waiting = [.. answers.Where(a => a.Records.Any(r => needsIt(r.Who))).SelectMany(a => a.Kinds)];
                logger.LogError(ex, "Which {What} people reach was not answered; the kinds {Kinds} stay as they are", what, waiting);
                answers.RemoveAll(a => a.Records.Any(r => needsIt(r.Who)));
            }
        }

        return new Dictionary<Guid, Reached>();
    }

    private async Task<List<Answer>> AskAsync(Func<int, bool> isDue, HashSet<int> started, int[] catchUp, CancellationToken ct)
    {
        List<Answer> answers = [];
        foreach (IWaitingSource source in sources)
        {
            long asked = timeProvider.GetTimestamp();
            try
            {
                List<WaitingNow> records = [.. (await source.GetAsync(ct)).Select(ToWaitingNow)];
                if (records.Where(r => !kinds.Agrees(r.Kind, r.Who)).Select(r => r.Kind).Distinct().ToArray() is { Length: > 0 } differ)
                {
                    // Told all the same, to who may act. The proofs count this line (run.mjs).
                    logger.LogError("Who is told of the kinds {Kinds} is not who «ما يصلني» offers them to", differ);
                }

                answers.Add(new Answer(
                    source.Kinds,
                    records,
                    Quiet: source.IsMorning ? [.. source.Kinds.Where(kind => !isDue(kind))] : null,
                    History: source.StartsWithHistory ? [.. source.Kinds.Where(kind => !started.Contains(kind))] : null,
                    CatchUp: [.. source.Kinds.Intersect(catchUp)]));
                Took($"{source.GetType().Name} with {records.Count} records", ref asked);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError(ex, "What waits in {Source} was not answered; its kinds {Kinds} stay as they are", source.GetType().Name, source.Kinds);
            }
        }

        return answers;
    }

    private static WaitingNow ToWaitingNow(WaitingRecord r) => new(r.Kind, r.RecordId, r.NameAr, WhoMayActOn(r), r.Date, (Stage)r.Stage, r.Days)
    {
        OpensId = r.OpensId,
        Text = r.Text,
    };

    private static WhoMayAct WhoMayActOn(WaitingRecord r) => new([.. r.AnyOf])
    {
        AllOf = [.. r.AllOf],
        OnlyEmployeeId = r.OnlyEmployeeId,
        FundId = r.FundId,
        AllFunds = r.AllFunds,
        DepartmentId = r.DepartmentId,
    };
}
