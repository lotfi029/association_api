namespace Notifications.Domain;

/// <summary>One record that waits, or waited, for someone: what a notification is about. There is one for each kind and record while
/// it is open. The record itself lives in its own module.</summary>
internal sealed class Matter
{
    private Matter()
    {
    }

    public Matter(WaitingNow record, DateTimeOffset openedAtUtc)
    {
        Id = Guid.CreateVersion7();
        Kind = record.Kind;
        RecordId = record.RecordId;
        NameAr = record.NameAr;
        OpensId = record.OpensId;
        Who = record.Who;
        OpenedAtUtc = openedAtUtc;
        Date = record.Date;
        Stage = record.Stage;
    }

    public Guid Id { get; private init; }
    public int Kind { get; private init; }
    public Guid RecordId { get; private init; }
    public string NameAr { get; private init; } = null!;

    /// <summary>What it opens, when that is not the record itself.</summary>
    public Guid? OpensId { get; private init; }

    public WhoMayAct Who { get; private set; } = null!;

    /// <summary>Who may act has changed, and the new ones are not told yet: they are when its kind is told next, which is the morning for a
    /// kind that follows a date.</summary>
    public bool HasNewPeople { get; private set; }

    /// <summary>The day it is about, for a kind that follows one. It never changes: the same record with another date is a new matter.</summary>
    public DateOnly? Date { get; private init; }

    /// <summary>What was told of it last.</summary>
    public Stage Stage { get; private set; }

    public DateTimeOffset OpenedAtUtc { get; private init; }

    /// <summary>«تم»: when nothing waited in it any more. Null while it is open.</summary>
    public DateTimeOffset? SolvedAtUtc { get; private set; }

    /// <summary>Who may act changed in its module: a document has another fund, an employee another department.</summary>
    public void Reassign(WhoMayAct who) => (Who, HasNewPeople) = (who, true);

    public void NewPeopleAreTold() => HasNewPeople = false;

    public void MoveTo(Stage stage) => Stage = stage;

    public void Solve(DateTimeOffset atUtc) => SolvedAtUtc ??= atUtc;

    /// <summary>It waits again soon after «تم» (<see cref="Comparison.ReopensWithin"/>).</summary>
    public void Reopen() => SolvedAtUtc = null;
}
