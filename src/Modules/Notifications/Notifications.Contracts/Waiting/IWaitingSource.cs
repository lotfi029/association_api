namespace Notifications.Contracts.Waiting;

/// <summary>One record that waits for someone now. <see cref="NameAr"/> is what the line below the text calls it: a name or a
/// document number, never an amount, an illness or a medical item. <see cref="AnyOf"/> is who may act: the holders of at least one
/// of these permissions.</summary>
/// <param name="Date">The day it is about, for a kind that follows one: the day a loan is to be returned. The same record with another
/// date is told anew. Never a date that moves by itself, such as today or one worked out from a setting.</param>
/// <param name="Stage">Where it stands to its day, for a kind that is told more than once.</param>
/// <param name="Days">The number of days its text says («خلال 7 أيام»): the setting the record was chosen by. The same for every record of
/// one kind and stage.</param>
public sealed record WaitingRecord(
    int Kind, Guid RecordId, string NameAr, IReadOnlyList<string> AnyOf, DateOnly? Date = null, WaitingStage Stage = WaitingStage.None, int? Days = null)
{
    /// <summary>What it opens, when that is not the record itself: a receipt opens its purchase order. The web gets this id instead.</summary>
    public Guid? OpensId { get; init; }

    /// <summary>Which of its kind's texts is said, for a kind that says one of several things (<c>KindDefinition.Texts</c>, from 0): an
    /// order received in full, or in part. What was sent keeps the text it was sent with.</summary>
    public int Text { get; init; }

    // Who may act, more narrowly (association_docs#292, "The module"). Each one that is set must hold as well as AnyOf; a person is
    // told, and may read it, only while all of them hold.

    /// <summary>Permissions the person must hold as well, every one of them: the health permission for a health need, or the second
    /// permission of a kind that needs two.</summary>
    public IReadOnlyList<string> AllOf { get; init; } = [];

    /// <summary>Only this employee: the person who made the record, or whom it is about. <see cref="AnyOf"/> may be empty then, and no
    /// permission is asked.</summary>
    public Guid? OnlyEmployeeId { get; init; }

    /// <summary>Only those who reach this fund (<see cref="Receivers.IFundReach"/>).</summary>
    public Guid? FundId { get; init; }

    /// <summary>Only those who reach every fund.</summary>
    public bool AllFunds { get; init; }

    /// <summary>Only those whose departments hold this one (<see cref="Receivers.IDepartmentReach"/>).</summary>
    public Guid? DepartmentId { get; init; }
}

/// <summary>Where a record stands to its day. The numbers are stored. A record that reaches a later stage of the same day is told once
/// more: it leaves the notification of the earlier stage for a new one.</summary>
public enum WaitingStage
{
    /// <summary>The kind is told once.</summary>
    None = 0,
    Before = 1,
    OnTheDay = 2,

    /// <summary>The day has passed: the row says «متأخر».</summary>
    Late = 3,
}

/// <summary>
/// "What waits now?" (ADR-NTF-1), implemented by each module for its own kinds and asked by the notification check. Consumed as a
/// set: a module adds a class, and <see cref="WaitingSourceRegistration.AddWaitingSources"/> finds it.
/// <para>There is no signed-in person here, so the answer covers everything, and it uses the rule of the module's own page, so the
/// two never disagree. The answer is whole: a record of <see cref="Kinds"/> that is not in it is solved.</para>
/// <para>A kind that only informs answers what happened lately, and must leave it out again (<see cref="HappenedLately"/>): the reader notices
/// nothing, and what is never left out is never deleted.</para>
/// <para>One that throws is a failed answer: nothing changes for its <see cref="Kinds"/>, and the other sources carry on.</para>
/// </summary>
public interface IWaitingSource
{
    /// <summary>How long a kind that only informs is answered for after it happened. Long enough for
    /// a check to see it, however long the server was down; after it the record is left out, so that its matter ends and is deleted in its time.</summary>
    static readonly TimeSpan HappenedLately = TimeSpan.FromDays(30);

    /// <summary>Every kind this source answers for, also when nothing waits in it.</summary>
    IReadOnlyList<int> Kinds { get; }

    /// <summary>These kinds follow a date or a number of days: they are told once a day, in the morning
    /// (<c>Notifications:MorningHour</c>, Cairo), and what is solved does not wait for it. The answer is what waits now, at any hour;
    /// the check holds the news back. A module with both sorts of kinds has a source for each sort.</summary>
    bool IsMorning => false;

    /// <summary>These kinds tell of something that happened, so what is in their first answer ever happened before they were live: nobody
    /// is told of it. Without it the first answer is told whole, as what waits must be.</summary>
    bool StartsWithHistory => false;

    Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default);
}
