using Beneficiaries.Contracts.Needs;
using Finance.Infrastructure.Needs;

namespace Finance.Infrastructure.Beneficiaries;

/// <summary>NWF N3 (04 "Contracts", D13/D24): Finance's expenses that point at needs through <c>fin.TransactionNeeds</c>.
/// <c>Numbers</c> = every linked expense, whatever its status (the link row is insert-only, so even a cancelled expense keeps
/// pointing at the need - the delete is refused, as Inventory does for a cancelled issue); <c>DraftNumbers</c> = the Draft
/// (or pre-NOAPP pending) ones waiting to be finished. One query.</summary>
internal sealed class FinanceNeedUsageProbe(FinanceDbContext db) : INeedUsageProbe
{
    public async Task<IReadOnlyList<NeedUsage>> GetAsync(IReadOnlyCollection<Guid> needIds, CancellationToken ct = default) =>
        [.. (await NeedExpenseLinks.ForNeedsAsync(db, [.. needIds.Distinct()], ct))
            .GroupBy(l => l.NeedId)
            .Select(g => new NeedUsage(
                g.Key, "المالية",
                [.. g.Select(l => l.Number).Distinct().Order(StringComparer.Ordinal)],
                [.. g.Where(NeedExpenseLinks.IsDraft).Select(l => l.Number).Distinct().Order(StringComparer.Ordinal)]))];
}
