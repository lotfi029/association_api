namespace Notifications.Contracts.Waiting;

/// <summary>One record that waits for someone now. <see cref="NameAr"/> is what the line below the text calls it: a name or a
/// document number, never an amount, an illness or a medical item. <see cref="AnyOf"/> is who may act: the holders of at least one
/// of these permissions.</summary>
public sealed record WaitingRecord(int Kind, Guid RecordId, string NameAr, IReadOnlyList<string> AnyOf);

/// <summary>
/// "What waits now?" (ADR-NTF-1), implemented by each module for its own kinds and asked by the notification check. Consumed as a
/// set: a module adds a class, and <see cref="WaitingSourceRegistration.AddWaitingSources"/> finds it.
/// <para>There is no signed-in person here, so the answer covers everything, and it uses the rule of the module's own page, so the
/// two never disagree. The answer is whole: a record of <see cref="Kinds"/> that is not in it is solved.</para>
/// <para>One that throws is a failed answer: nothing changes for its <see cref="Kinds"/>, and the other sources carry on.</para>
/// </summary>
public interface IWaitingSource
{
    /// <summary>Every kind this source answers for, also when nothing waits in it.</summary>
    IReadOnlyList<int> Kinds { get; }

    Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default);
}
