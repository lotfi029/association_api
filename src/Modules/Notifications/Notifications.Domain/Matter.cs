namespace Notifications.Domain;

/// <summary>One record that waits, or waited, for someone: what a notification is about. There is one for each kind and record while
/// it is open. The record itself lives in its own module.</summary>
internal sealed class Matter
{
    private Matter()
    {
    }

    public Matter(int kind, Guid recordId, string nameAr, IReadOnlyList<string> anyOf, DateTimeOffset openedAtUtc)
    {
        Id = Guid.CreateVersion7();
        Kind = kind;
        RecordId = recordId;
        NameAr = nameAr;
        AnyOf = [.. anyOf];
        OpenedAtUtc = openedAtUtc;
    }

    public Guid Id { get; private init; }
    public int Kind { get; private init; }
    public Guid RecordId { get; private init; }
    public string NameAr { get; private init; } = null!;

    /// <summary>Who may act on it, and so who is told and may read it: the holders of at least one of these permissions.</summary>
    public string[] AnyOf { get; private init; } = null!;

    public DateTimeOffset OpenedAtUtc { get; private init; }

    /// <summary>«تم»: when nothing waited in it any more. Null while it is open.</summary>
    public DateTimeOffset? SolvedAtUtc { get; private set; }

    public void Solve(DateTimeOffset atUtc) => SolvedAtUtc ??= atUtc;

    /// <summary>It waits again soon after «تم» (<see cref="Comparison.ReopensWithin"/>).</summary>
    public void Reopen() => SolvedAtUtc = null;
}
