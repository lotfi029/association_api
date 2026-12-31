using Hr.Contracts;
using Notifications.Contracts.Receivers;
using Notifications.Domain;

namespace Notifications.Infrastructure.Receivers;

/// <summary>The funds and the departments that people reach now, as the modules that own them answer. Where no module answers, nobody
/// reaches any.</summary>
internal sealed class PeopleReach(IEnumerable<IFundReach> funds, IEnumerable<IDepartmentReach> departments)
{
    public async Task<IReadOnlyDictionary<Guid, Reached>> FundsAsync(IReadOnlyCollection<EmployeeAccess> people, CancellationToken ct) =>
        funds.SingleOrDefault() is { } module ? Reached(await module.GetAsync(Held(people), ct)) : Nobody;

    public async Task<IReadOnlyDictionary<Guid, Reached>> DepartmentsAsync(IReadOnlyCollection<EmployeeAccess> people, CancellationToken ct) =>
        departments.SingleOrDefault() is { } module ? Reached(await module.GetAsync(Held(people), ct)) : Nobody;

    /// <summary>One person, with what they hold and reach now.</summary>
    public async Task<Receiver> ReceiverAsync(EmployeeAccess person, CancellationToken ct) => new(person.EmployeeId, person.Permissions)
    {
        Funds = (await FundsAsync([person], ct)).GetValueOrDefault(person.EmployeeId, Domain.Reached.Nothing),
        Departments = (await DepartmentsAsync([person], ct)).GetValueOrDefault(person.EmployeeId, Domain.Reached.Nothing),
    };

    private static readonly Dictionary<Guid, Reached> Nobody = [];

    private static Dictionary<Guid, IReadOnlySet<string>> Held(IReadOnlyCollection<EmployeeAccess> people) =>
        people.ToDictionary(p => p.EmployeeId, p => p.Permissions);

    private static Dictionary<Guid, Reached> Reached(IReadOnlyDictionary<Guid, Reach> answer) =>
        answer.ToDictionary(a => a.Key, a => new Reached(a.Value.All, a.Value.Ids));
}
