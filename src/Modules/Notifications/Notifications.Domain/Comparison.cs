namespace Notifications.Domain;

/// <summary>A record as a module's answer has it.</summary>
internal sealed record WaitingNow(int Kind, Guid RecordId, string NameAr, IReadOnlyList<string> AnyOf);

/// <summary>What one source answered for its kinds.</summary>
internal sealed record Answer(IReadOnlyList<int> Kinds, IReadOnlyList<WaitingNow> Records);

/// <summary>Someone who can be told, with the permissions they hold now.</summary>
internal sealed record Receiver(Guid EmployeeId, IReadOnlySet<string> Permissions);

/// <summary>What a check has to write.</summary>
internal sealed record Changes(IReadOnlyList<Matter> Opened, IReadOnlyList<Matter> Solved, IReadOnlyList<Notification> Sent);

/// <summary>The heart of the check: what was told, against what waits now. No database, no clock and nothing changed here.
/// <para>A source that failed is left out of the answers, so its kinds are in none of them and stay as they are.</para></summary>
internal static class Comparison
{
    public static Changes Compare(
        IReadOnlyCollection<Matter> open, IReadOnlyCollection<Answer> answers, IReadOnlyCollection<Receiver> receivers, DateTimeOffset now)
    {
        Dictionary<(int, Guid), WaitingNow> waiting = answers.SelectMany(a => a.Records)
            .DistinctBy(r => (r.Kind, r.RecordId))
            .ToDictionary(r => (r.Kind, r.RecordId));
        HashSet<int> answered = [.. answers.SelectMany(a => a.Kinds)];
        HashSet<(int, Guid)> told = [.. open.Select(m => (m.Kind, m.RecordId))];

        List<Matter> solved = [.. open.Where(m => answered.Contains(m.Kind) && !waiting.ContainsKey((m.Kind, m.RecordId)))];
        List<Matter> opened =
        [
            .. waiting.Where(w => !told.Contains(w.Key)).Select(w => new Matter(w.Value.Kind, w.Value.RecordId, w.Value.NameAr, w.Value.AnyOf, now)),
        ];
        List<Notification> sent =
        [
            .. from receiver in receivers
               from kind in opened.Where(m => m.AnyOf.Any(receiver.Permissions.Contains)).GroupBy(m => m.Kind)
               select new Notification(receiver.EmployeeId, kind.Key, kind, now),
        ];

        return new Changes(opened, solved, sent);
    }
}
