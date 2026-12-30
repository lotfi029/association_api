namespace Notifications.Domain;

/// <summary>One record that waits, or waited, for someone: what a notification is about. There is one for each kind and record while
/// it is open. The record itself lives in its own module.</summary>
internal sealed class Matter
{
    private Matter()
    {
    }

    public Matter(WaitingNow record, DateTimeOffset openedAtUtc)
        : this(record.Kind, record.RecordId, record.NameAr, record.AnyOf, openedAtUtc, record.Date, record.Stage)
    {
        OpensId = record.OpensId;
        Reassign(record);
    }

    public Matter(int kind, Guid recordId, string nameAr, IReadOnlyList<string> anyOf, DateTimeOffset openedAtUtc, DateOnly? date = null, Stage stage = Stage.None)
    {
        Id = Guid.CreateVersion7();
        Kind = kind;
        RecordId = recordId;
        NameAr = nameAr;
        AnyOf = [.. anyOf];
        OpenedAtUtc = openedAtUtc;
        Date = date;
        Stage = stage;
    }

    public Guid Id { get; private init; }
    public int Kind { get; private init; }
    public Guid RecordId { get; private init; }
    public string NameAr { get; private init; } = null!;

    /// <summary>What it opens, when that is not the record itself.</summary>
    public Guid? OpensId { get; private init; }

    // Who may act on it, and so who is told and may read it (Receiver.MayActOn). Each one that is set must hold.

    /// <summary>The holders of at least one of these permissions. Empty asks none; then <see cref="OnlyEmployeeId"/> is set.</summary>
    public string[] AnyOf { get; private set; } = null!;

    /// <summary>The holders of every one of these permissions.</summary>
    public string[] AllOf { get; private set; } = [];

    /// <summary>This employee alone.</summary>
    public Guid? OnlyEmployeeId { get; private set; }

    /// <summary>Those who reach this fund.</summary>
    public Guid? FundId { get; private set; }

    /// <summary>Those who reach every fund.</summary>
    public bool AllFunds { get; private set; }

    /// <summary>Those whose departments hold this one.</summary>
    public Guid? DepartmentId { get; private set; }

    /// <summary>The day it is about, for a kind that follows one. It never changes: the same record with another date is a new matter.</summary>
    public DateOnly? Date { get; private init; }

    /// <summary>What was told of it last.</summary>
    public Stage Stage { get; private set; }

    public DateTimeOffset OpenedAtUtc { get; private init; }

    /// <summary>«تم»: when nothing waited in it any more. Null while it is open.</summary>
    public DateTimeOffset? SolvedAtUtc { get; private set; }

    /// <summary>Who may act changed in its module: a document has another fund, an employee another department.</summary>
    public void Reassign(WaitingNow record)
    {
        AnyOf = [.. record.AnyOf];
        AllOf = [.. record.AllOf];
        OnlyEmployeeId = record.OnlyEmployeeId;
        FundId = record.FundId;
        AllFunds = record.AllFunds;
        DepartmentId = record.DepartmentId;
    }

    /// <summary>The people who may act are still those of the record.</summary>
    public bool IsAssignedAs(WaitingNow record) =>
        AnyOf.SequenceEqual(record.AnyOf) && AllOf.SequenceEqual(record.AllOf)
        && (OnlyEmployeeId, FundId, AllFunds, DepartmentId) == (record.OnlyEmployeeId, record.FundId, record.AllFunds, record.DepartmentId);

    public void MoveTo(Stage stage) => Stage = stage;

    public void Solve(DateTimeOffset atUtc) => SolvedAtUtc ??= atUtc;

    /// <summary>It waits again soon after «تم» (<see cref="Comparison.ReopensWithin"/>).</summary>
    public void Reopen() => SolvedAtUtc = null;
}
