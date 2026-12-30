namespace Notifications.Domain;

/// <summary>A record as a module's answer has it.</summary>
internal sealed record WaitingNow(int Kind, Guid RecordId, string NameAr, IReadOnlyList<string> AnyOf, DateOnly? Date = null, Stage Stage = Stage.None, int? Days = null);

/// <summary>What one source answered for its kinds. Nothing is told now for the kinds in <see cref="Quiet"/>: it is not their morning
/// (<see cref="Morning.IsDue"/>). What is solved does not wait.</summary>
internal sealed record Answer(IReadOnlyList<int> Kinds, IReadOnlyList<WaitingNow> Records, IReadOnlyList<int>? Quiet = null);

/// <summary>Someone who can be told, with the permissions they hold now.</summary>
internal sealed record Receiver(Guid EmployeeId, IReadOnlySet<string> Permissions);

/// <summary>What a check has to write. <paramref name="Moved"/> reached a later stage, and <paramref name="Emptied"/> are the notifications
/// of the earlier stage that hold nothing any more: they go. <paramref name="Left"/> is what the others of that stage no longer hold.</summary>
internal sealed record Changes(
    IReadOnlyList<Matter> Opened, IReadOnlyList<Matter> Solved, IReadOnlyList<Notification> Sent,
    IReadOnlyList<(Matter Matter, Stage Stage)> Moved, IReadOnlyList<Notification> Emptied, IReadOnlyList<NotificationMatter> Left);

/// <summary>The heart of the check: what was told, against what waits now. No database, no clock and nothing changed here.
/// <para>A source that failed is left out of the answers, so its kinds are in none of them and stay as they are.</para></summary>
internal static class Comparison
{
    /// <param name="earlier">The notifications that hold what is <see cref="Moving"/>, each with all it holds.</param>
    public static Changes Compare(
        IReadOnlyCollection<Matter> open, IReadOnlyCollection<Answer> answers, IReadOnlyCollection<Receiver> receivers, DateTimeOffset now,
        IReadOnlyCollection<Notification>? earlier = null)
    {
        Dictionary<(int, Guid), WaitingNow> waiting = Waiting(answers);
        HashSet<int> answered = [.. answers.SelectMany(a => a.Kinds)];
        HashSet<int> quiet = Quiet(answers);

        // With another date the record waits anew: what was told of the old one is over.
        List<Matter> solved =
        [
            .. open.Where(m => answered.Contains(m.Kind) && !(waiting.TryGetValue((m.Kind, m.RecordId), out WaitingNow? record) && record.Date == m.Date)),
        ];
        HashSet<(int, Guid)> told = [.. open.Except(solved).Select(m => (m.Kind, m.RecordId))];
        List<Matter> opened =
        [
            .. waiting.Where(w => !told.Contains(w.Key) && !quiet.Contains(w.Value.Kind))
                .Select(w => new Matter(w.Value.Kind, w.Value.RecordId, w.Value.NameAr, w.Value.AnyOf, now, w.Value.Date, w.Value.Stage)),
        ];
        List<(Matter Matter, Stage Stage)> moved = Moving(open, answers);
        HashSet<Guid> movedIds = [.. moved.Select(m => m.Matter.Id)];
        // Who was told of the earlier stage is told of the later one even if they may not act now: it is there when they may again.
        HashSet<(Guid EmployeeId, Guid MatterId)> toldEarlier =
        [
            .. (earlier ?? []).SelectMany(n => n.Matters.Where(l => movedIds.Contains(l.MatterId)), (n, l) => (n.EmployeeId, l.MatterId)),
        ];
        IEnumerable<Receiver> others = toldEarlier.Select(t => t.EmployeeId).Except(receivers.Select(r => r.EmployeeId))
            .Select(id => new Receiver(id, new HashSet<string>()));
        List<Notification> sent =
        [
            .. from receiver in receivers.Concat(others)
               from news in opened.Select(m => (Matter: m, m.Stage)).Concat(moved)
                   .Where(n => n.Matter.AnyOf.Any(receiver.Permissions.Contains) || toldEarlier.Contains((receiver.EmployeeId, n.Matter.Id)))
                   .GroupBy(n => (n.Matter.Kind, n.Stage))
               let first = news.First().Matter
               select new Notification(
                   receiver.EmployeeId, news.Key.Kind, news.Select(n => n.Matter), now, news.Key.Stage, waiting[(first.Kind, first.RecordId)].Days),
        ];

        List<Notification> emptied = [.. (earlier ?? []).Where(n => n.Matters.All(l => movedIds.Contains(l.MatterId)))];
        List<NotificationMatter> left = [.. (earlier ?? []).Except(emptied).SelectMany(n => n.Matters).Where(l => movedIds.Contains(l.MatterId))];
        return new Changes(opened, solved, sent, moved, emptied, left);
    }

    /// <summary>The open matters that reached a later stage of the same day, unless nothing is told of their kind now.</summary>
    public static List<(Matter Matter, Stage Stage)> Moving(IReadOnlyCollection<Matter> open, IReadOnlyCollection<Answer> answers)
    {
        Dictionary<(int, Guid), WaitingNow> waiting = Waiting(answers);
        HashSet<int> quiet = Quiet(answers);
        return
        [
            .. from matter in open
               where !quiet.Contains(matter.Kind)
               let record = waiting.GetValueOrDefault((matter.Kind, matter.RecordId))
               where record is not null && record.Date == matter.Date && record.Stage > matter.Stage
               select (matter, record.Stage),
        ];
    }

    private static Dictionary<(int, Guid), WaitingNow> Waiting(IReadOnlyCollection<Answer> answers) => answers.SelectMany(a => a.Records)
        .DistinctBy(r => (r.Kind, r.RecordId))
        .ToDictionary(r => (r.Kind, r.RecordId));

    private static HashSet<int> Quiet(IReadOnlyCollection<Answer> answers) => [.. answers.SelectMany(a => a.Quiet ?? [])];
}
