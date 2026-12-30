namespace Notifications.Contracts.Receivers;

/// <summary>What a person reaches of one sort of thing: all of them, or only these.</summary>
public sealed record Reach(bool All, IReadOnlySet<Guid> Ids)
{
    public static readonly Reach Everything = new(true, new HashSet<Guid>());

    public bool Holds(Guid id) => All || Ids.Contains(id);
}

/// <summary>Which funds each of these employees reaches now, by the rule of the finance pages. Implemented by Finance (association_docs#302)
/// and asked by the notification check and by every read of a person's notifications, for the records told inside one fund
/// (<c>WaitingRecord.FundId</c>, <c>WaitingRecord.AllFunds</c>). An employee who is not in the answer reaches none.</summary>
public interface IFundReach
{
    /// <param name="held">The employees asked about, each with every permission they hold now: who asks has read them already.</param>
    /// <param name="ct">Stops the read.</param>
    Task<IReadOnlyDictionary<Guid, Reach>> GetAsync(IReadOnlyDictionary<Guid, IReadOnlySet<string>> held, CancellationToken ct = default);
}

/// <summary>Which departments each of these employees' scope holds now, by the rule of the employees page. Implemented by Hr
/// (association_docs#303), for the records told inside one department (<c>WaitingRecord.DepartmentId</c>). An employee who is not in the
/// answer reaches none.</summary>
public interface IDepartmentReach
{
    /// <inheritdoc cref="IFundReach.GetAsync"/>
    Task<IReadOnlyDictionary<Guid, Reach>> GetAsync(IReadOnlyDictionary<Guid, IReadOnlySet<string>> held, CancellationToken ct = default);
}
