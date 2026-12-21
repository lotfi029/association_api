using Finance.Contracts.Needs;
using Finance.Domain.Enums;

namespace Finance.Infrastructure.Needs;

/// <summary>NWF N3: <see cref="INeedExpenseReader"/> over <c>fin.TransactionNeeds</c> - one query for a page of needs.</summary>
internal sealed class NeedExpenseReader(FinanceDbContext db) : INeedExpenseReader
{
    public async Task<IReadOnlyList<NeedExpenseState>> GetAsync(IReadOnlyCollection<Guid> needIds, CancellationToken ct = default) =>
        [.. (await NeedExpenseLinks.ForNeedsAsync(db, [.. needIds.Distinct()], ct))
            .OrderBy(l => l.NeedId).ThenBy(l => l.Number, StringComparer.Ordinal)
            .Select(l => new NeedExpenseState(l.NeedId, l.TransactionId, l.Number, StateOf(l)))];

    private static string StateOf(NeedExpenseLink link) => link switch
    {
        { Reversed: true } => "Reversed",
        { Status: TransactionStatus.Approved } => "Posted",
        { Status: TransactionStatus.Cancelled } => "Cancelled",
        { Status: TransactionStatus.Rejected } => "Rejected",
        _ => "Draft",
    };
}
