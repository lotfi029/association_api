using Finance.Contracts;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Receivers;

namespace Finance.Infrastructure.Access;

/// <summary>The rule of <see cref="FundContext"/> for any employees, not only the one who asks: every fund with
/// <c>Finance.Funds.AllFunds</c>, else the funds given to them (<see cref="FundGrants"/>). One employee is asked for by each read of
/// their notifications, so that one is read alone.</summary>
internal sealed class FundReach(FinanceDbContext db, IEmployeeAccessReader access) : IFundReach
{
    public async Task<IReadOnlyDictionary<Guid, Reach>> GetAsync(IReadOnlyCollection<Guid> employeeIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. employeeIds.Distinct()];
        IEnumerable<EmployeeAccess> people = ids.Length switch
        {
            0 => [],
            1 => await access.GetAsync(ids[0], ct) is EmployeeAccess one ? [one] : [],
            _ => (await access.GetAllAsync(ct)).IntersectBy(ids, p => p.EmployeeId),
        };
        ILookup<bool, Guid> byAll = people.ToLookup(p => p.Permissions.Contains(FinancePermissions.Funds.AllFunds), p => p.EmployeeId);
        var reach = byAll[true].ToDictionary(id => id, _ => Reach.Everything);
        Guid[] limited = [.. byAll[false]];
        if (limited.Length > 0)
        {
            ILookup<Guid, Guid> granted = (await FundGrants.Of(db, limited).ToListAsync(ct)).ToLookup(g => g.EmployeeId, g => g.FundId);
            foreach (Guid id in limited)
            {
                reach.Add(id, new Reach(false, granted[id].ToHashSet()));
            }
        }

        return reach;
    }
}
