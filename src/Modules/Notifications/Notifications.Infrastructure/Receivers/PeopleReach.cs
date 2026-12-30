using Notifications.Contracts.Receivers;
using Notifications.Domain;

namespace Notifications.Infrastructure.Receivers;

/// <summary>The funds and the departments that people reach now, as the modules that own them answer. Where no module answers, nobody
/// reaches any.</summary>
internal sealed class PeopleReach(IEnumerable<IFundReach> funds, IEnumerable<IDepartmentReach> departments)
{
    public async Task<IReadOnlyDictionary<Guid, Reached>> FundsAsync(IReadOnlyCollection<Guid> employeeIds, CancellationToken ct) =>
        funds.SingleOrDefault() is { } module ? Reached(await module.GetAsync(employeeIds, ct)) : Nobody;

    public async Task<IReadOnlyDictionary<Guid, Reached>> DepartmentsAsync(IReadOnlyCollection<Guid> employeeIds, CancellationToken ct) =>
        departments.SingleOrDefault() is { } module ? Reached(await module.GetAsync(employeeIds, ct)) : Nobody;

    private static readonly Dictionary<Guid, Reached> Nobody = [];

    private static Dictionary<Guid, Reached> Reached(IReadOnlyDictionary<Guid, Reach> answer) =>
        answer.ToDictionary(a => a.Key, a => new Reached(a.Value.All, a.Value.Ids));
}
