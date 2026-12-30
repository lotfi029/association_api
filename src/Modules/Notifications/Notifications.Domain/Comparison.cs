namespace Notifications.Domain;

/// <summary>A record as a module's answer has it.</summary>
internal sealed record WaitingNow(int Kind, Guid RecordId, string NameAr, WhoMayAct Who, DateOnly? Date = null, Stage Stage = Stage.None, int? Days = null)
{
    public Guid? OpensId { get; init; }
    public int Text { get; init; }
}

/// <summary>What one source answered for its kinds. Nothing is told now for the kinds in <see cref="Quiet"/>: it is not their morning
/// (<see cref="Morning.IsDue"/>). What is solved does not wait. The kinds in <see cref="History"/> tell of what happened and are answered for
/// the first time: their records are kept, so that they are not news later, and nobody is told of them. The kinds in
/// <see cref="CatchUp"/> have the first morning after the center was opened for everyone: what is
/// open is told to each person who may act and has no notification of it.</summary>
internal sealed record Answer(
    IReadOnlyList<int> Kinds, IReadOnlyList<WaitingNow> Records, IReadOnlyList<int>? Quiet = null, IReadOnlyList<int>? History = null,
    IReadOnlyList<int>? CatchUp = null);

/// <summary>What a check has to write. <paramref name="Moved"/> reached a later stage, and <paramref name="Emptied"/> are the notifications
/// of the earlier stage that hold nothing any more: they go. <paramref name="Left"/> is what the others of that stage no longer hold.
/// <paramref name="Reassigned"/> wait still, for other people than before, who read it from now on. For the new ones it came from then on, so
/// who of them has no notification of it is told, now or in the kind's next morning (<paramref name="NewPeopleTold"/>).</summary>
internal sealed record Changes(
    IReadOnlyList<Matter> Opened, IReadOnlyList<Matter> Reopened, IReadOnlyList<Matter> Solved, IReadOnlyList<Notification> Sent,
    IReadOnlyList<(Matter Matter, Stage Stage)> Moved, IReadOnlyList<Notification> Emptied, IReadOnlyList<NotificationMatter> Left,
    IReadOnlyList<(Matter Matter, WhoMayAct Who)> Reassigned, IReadOnlyList<Matter> NewPeopleTold);

/// <summary>The heart of the check: what was told, against what waits now. No database, no clock and nothing changed here.
/// <para>A source that failed is left out of the answers, so its kinds are in none of them and stay as they are.</para></summary>
internal static class Comparison
{
    /// <summary>A record that waits again sooner than this after it was solved is the same matter: its notification reopens.</summary>
    public static readonly TimeSpan ReopensWithin = TimeSpan.FromHours(24);

    /// <param name="known">What was told and still waits, and what was solved less than <see cref="ReopensWithin"/> ago.</param>
    /// <param name="earlier">The notifications that hold what is <see cref="Moving"/> or <see cref="CatchingUp"/>, each with all it holds.</param>
    /// <param name="oneEach">The kinds whose records are never told together.</param>
    /// <param name="turnedOff">The kinds each person turned off: nothing new of one reaches them, and what they have of it stays as it is.</param>
    public static Changes Compare(
        IReadOnlyCollection<Matter> known, IReadOnlyCollection<Answer> answers, IReadOnlyCollection<Receiver> receivers, DateTimeOffset now,
        IReadOnlyCollection<Notification>? earlier = null, IReadOnlyCollection<int>? oneEach = null,
        IReadOnlySet<(Guid EmployeeId, int Kind)>? turnedOff = null)
    {
        earlier = [.. (earlier ?? []).Where(n => turnedOff?.Contains((n.EmployeeId, n.Kind)) != true)];
        Dictionary<(int, Guid), WaitingNow> waiting = Waiting(answers);
        HashSet<int> answered = [.. answers.SelectMany(a => a.Kinds)];
        HashSet<int> quiet = Quiet(answers);
        List<Matter> open = [.. known.Where(m => m.SolvedAtUtc is null)];

        // With another date the record waits anew: what was told of the old one is over.
        List<Matter> solved = [.. open.Where(m => answered.Contains(m.Kind) && !Waits(m, waiting))];
        List<Matter> reopened = Reopened(known, waiting, now);
        HashSet<(int, Guid)> told = [.. open.Except(solved).Concat(reopened).Select(m => (m.Kind, m.RecordId))];
        List<Matter> opened =
        [
            .. waiting.Where(w => !told.Contains(w.Key) && !quiet.Contains(w.Value.Kind))
                .Select(w => new Matter(w.Value, now)),
        ];
        HashSet<int> history = [.. answers.SelectMany(a => a.History ?? [])];
        List<(Matter Matter, Stage Stage)> moved = Moving(known, answers, now);
        HashSet<Guid> movedIds = [.. moved.Select(m => m.Matter.Id)];
        // What moved is told to everyone who may act anyway.
        List<Matter> caughtUp = [.. CatchingUp(known, answers, now).Where(m => !movedIds.Contains(m.Id))];
        // By who may act from now on, which the matters that waited already do not say yet.
        var asItIsNow = moved.Select(m => m.Matter).Concat(caughtUp)
            .ToDictionary(m => m.Id, m => new Matter(waiting[(m.Kind, m.RecordId)], now));
        HashSet<(Guid EmployeeId, Guid MatterId)> has = [.. earlier.SelectMany(n => n.Matters, (n, l) => (n.EmployeeId, l.MatterId))];
        // Who was told of the earlier stage is told of the later one even if they may not act now: it is there when they may again.
        HashSet<(Guid EmployeeId, Guid MatterId)> toldEarlier = [.. has.Where(h => movedIds.Contains(h.MatterId))];
        IEnumerable<Receiver> others = toldEarlier.Select(t => t.EmployeeId).Except(receivers.Select(r => r.EmployeeId))
            .Select(id => new Receiver(id, new HashSet<string>()));
        List<Notification> sent =
        [
            .. from receiver in opened.Count + moved.Count + caughtUp.Count == 0 ? [] : receivers.Concat(others)
               let mayActOn = receiver.MayActOn().Compile()
               from news in opened.Where(m => !history.Contains(m.Kind)).Select(m => (Matter: m, m.Stage)).Concat(moved)
                   .Concat(caughtUp.Where(m => !has.Contains((receiver.EmployeeId, m.Id))).Select(m => (Matter: m, m.Stage)))
                   .Where(n => turnedOff?.Contains((receiver.EmployeeId, n.Matter.Kind)) != true)
                   .Where(n => mayActOn(asItIsNow.GetValueOrDefault(n.Matter.Id, n.Matter)) || toldEarlier.Contains((receiver.EmployeeId, n.Matter.Id)))
                   .GroupBy(n => (n.Matter.Kind, n.Stage, Alone: oneEach?.Contains(n.Matter.Kind) == true ? n.Matter.Id : (Guid?)null))
               let first = waiting[(news.Key.Kind, news.First().Matter.RecordId)]
               select new Notification(receiver.EmployeeId, news.Key.Kind, news.Select(n => n.Matter), now, news.Key.Stage, first.Days) { Text = first.Text },
        ];

        List<(Matter Matter, WhoMayAct Who)> reassigned =
        [
            .. open.Except(solved).Concat(reopened).Select(m => (Matter: m, Now: waiting.GetValueOrDefault((m.Kind, m.RecordId))))
                .Where(m => m.Now is not null && IsReassigned(m.Matter, m.Now))
                .Select(m => (m.Matter, m.Now!.Who)),
        ];

        List<Notification> emptied = [.. earlier.Where(n => n.Matters.All(l => movedIds.Contains(l.MatterId)))];
        List<NotificationMatter> left = [.. earlier.Except(emptied).SelectMany(n => n.Matters).Where(l => movedIds.Contains(l.MatterId))];
        return new Changes(opened, reopened, solved, sent, moved, emptied, left, reassigned, WithNewPeople(known, answers, now));
    }

    /// <summary>What waits still, or again, and has reached a later stage of the same day, unless nothing is told of its kind now.</summary>
    public static List<(Matter Matter, Stage Stage)> Moving(IReadOnlyCollection<Matter> known, IReadOnlyCollection<Answer> answers, DateTimeOffset now)
    {
        Dictionary<(int, Guid), WaitingNow> waiting = Waiting(answers);
        HashSet<int> quiet = Quiet(answers);
        return
        [
            .. from matter in StillWaiting(known, waiting, now)
               where !quiet.Contains(matter.Kind)
               let stage = waiting[(matter.Kind, matter.RecordId)].Stage
               where stage > matter.Stage
               select (matter, stage),
        ];
    }

    /// <summary>What waits still, or again, and is told now to who may act and has no notification of it: the kinds that have their first
    /// morning since the center was opened for everyone, and the matters <see cref="WithNewPeople"/>.</summary>
    public static List<Matter> CatchingUp(IReadOnlyCollection<Matter> known, IReadOnlyCollection<Answer> answers, DateTimeOffset now)
    {
        HashSet<int> kinds = [.. answers.SelectMany(a => a.CatchUp ?? [])];
        return [.. (kinds.Count == 0 ? [] : StillWaiting(known, Waiting(answers), now).Where(m => kinds.Contains(m.Kind))).Union(WithNewPeople(known, answers, now))];
    }

    /// <summary>What waits still, or again, for other people than when it was told last, unless nothing is told of its kind now.</summary>
    private static List<Matter> WithNewPeople(IReadOnlyCollection<Matter> known, IReadOnlyCollection<Answer> answers, DateTimeOffset now)
    {
        Dictionary<(int, Guid), WaitingNow> waiting = Waiting(answers);
        HashSet<int> quiet = Quiet(answers);
        return
        [
            .. StillWaiting(known, waiting, now)
                .Where(m => !quiet.Contains(m.Kind) && (m.HasNewPeople || IsReassigned(m, waiting[(m.Kind, m.RecordId)]))),
        ];
    }

    private static bool IsReassigned(Matter matter, WaitingNow now) => matter.Who != now.Who;

    private static IEnumerable<Matter> StillWaiting(IReadOnlyCollection<Matter> known, Dictionary<(int, Guid), WaitingNow> waiting, DateTimeOffset now) =>
        known.Where(m => m.SolvedAtUtc is null && Waits(m, waiting)).Concat(Reopened(known, waiting, now));

    /// <summary>The last matter of a record that waits again, unless its date has changed: that is always new.</summary>
    private static List<Matter> Reopened(IReadOnlyCollection<Matter> known, Dictionary<(int, Guid), WaitingNow> waiting, DateTimeOffset now)
    {
        HashSet<(int, Guid)> open = [.. known.Where(m => m.SolvedAtUtc is null).Select(m => (m.Kind, m.RecordId))];
        return
        [
            .. known.Where(m => m.SolvedAtUtc is { } solvedAt && now - solvedAt < ReopensWithin)
                .Where(m => !open.Contains((m.Kind, m.RecordId)))
                .GroupBy(m => (m.Kind, m.RecordId))
                .Select(ofRecord => ofRecord.MaxBy(m => m.SolvedAtUtc)!)
                .Where(m => Waits(m, waiting)),
        ];
    }

    /// <summary>Its record waits, for the same date.</summary>
    private static bool Waits(Matter matter, Dictionary<(int, Guid), WaitingNow> waiting) =>
        waiting.TryGetValue((matter.Kind, matter.RecordId), out WaitingNow? record) && record.Date == matter.Date;

    private static Dictionary<(int, Guid), WaitingNow> Waiting(IReadOnlyCollection<Answer> answers) => answers.SelectMany(a => a.Records)
        .DistinctBy(r => (r.Kind, r.RecordId))
        .ToDictionary(r => (r.Kind, r.RecordId));

    private static HashSet<int> Quiet(IReadOnlyCollection<Answer> answers) => [.. answers.SelectMany(a => a.Quiet ?? [])];
}
