namespace Notifications.Domain;

/// <summary>A record as a module's answer has it.</summary>
internal sealed record WaitingNow(int Kind, Guid RecordId, string NameAr, IReadOnlyList<string> AnyOf);

/// <summary>What one source answered for its kinds.</summary>
internal sealed record Answer(IReadOnlyList<int> Kinds, IReadOnlyList<WaitingNow> Records);

/// <summary>Someone who can be told, with the permissions they hold now.</summary>
internal sealed record Receiver(Guid EmployeeId, IReadOnlySet<string> Permissions);

/// <summary>What a check has to write.</summary>
internal sealed record Changes(IReadOnlyList<Matter> Opened, IReadOnlyList<Matter> Reopened, IReadOnlyList<Matter> Solved, IReadOnlyList<Notification> Sent);

/// <summary>The heart of the check: what was told, against what waits now. No database, no clock and nothing changed here.
/// <para>A source that failed is left out of the answers, so its kinds are in none of them and stay as they are.</para></summary>
internal static class Comparison
{
    /// <summary>A record that waits again sooner than this after it was solved is the same matter: its notification reopens.</summary>
    public static readonly TimeSpan ReopensWithin = TimeSpan.FromHours(24);

    /// <param name="known">What was told and still waits, and what was solved less than <see cref="ReopensWithin"/> ago.</param>
    public static Changes Compare(
        IReadOnlyCollection<Matter> known, IReadOnlyCollection<Answer> answers, IReadOnlyCollection<Receiver> receivers, DateTimeOffset now)
    {
        Dictionary<(int, Guid), WaitingNow> waiting = answers.SelectMany(a => a.Records)
            .DistinctBy(r => (r.Kind, r.RecordId))
            .ToDictionary(r => (r.Kind, r.RecordId));
        HashSet<int> answered = [.. answers.SelectMany(a => a.Kinds)];
        List<Matter> open = [.. known.Where(m => m.SolvedAtUtc is null)];
        HashSet<(int, Guid)> told = [.. open.Select(m => (m.Kind, m.RecordId))];

        List<Matter> solved = [.. open.Where(m => answered.Contains(m.Kind) && !waiting.ContainsKey((m.Kind, m.RecordId)))];

        // A changed date is always a new matter, so a dated kind (association_docs#294) compares the date here too.
        List<Matter> reopened =
        [
            .. known.Where(m => m.SolvedAtUtc is { } solvedAt && now - solvedAt < ReopensWithin)
                .Where(m => waiting.ContainsKey((m.Kind, m.RecordId)) && !told.Contains((m.Kind, m.RecordId)))
                .GroupBy(m => (m.Kind, m.RecordId))
                .Select(ofRecord => ofRecord.MaxBy(m => m.SolvedAtUtc)!),
        ];

        told.UnionWith(reopened.Select(m => (m.Kind, m.RecordId)));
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

        return new Changes(opened, reopened, solved, sent);
    }
}
