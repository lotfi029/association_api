using Finance.Contracts;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Receivers;

namespace Finance.Infrastructure.Access;

/// <summary>The rule of <see cref="FundContext"/> for any employees, not only the one who asks: every fund with
/// <c>Finance.Funds.AllFunds</c>, else the funds given to them (<see cref="FundGrants"/>).</summary>
internal sealed class FundReach(FinanceDbContext db) : IFundReach
{
    public async Task<IReadOnlyDictionary<Guid, Reach>> GetAsync(IReadOnlyDictionary<Guid, IReadOnlySet<string>> held, CancellationToken ct = default)
    {
        ILookup<bool, Guid> byAll = held.ToLookup(p => p.Value.Contains(FinancePermissions.Funds.AllFunds), p => p.Key);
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
