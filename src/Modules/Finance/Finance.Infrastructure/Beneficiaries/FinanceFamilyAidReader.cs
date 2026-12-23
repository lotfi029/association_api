using Beneficiaries.Contracts;
using Finance.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Beneficiaries;

/// <summary>The last posted expense paid to each family, not reversed.</summary>
internal sealed class FinanceFamilyAidReader(FinanceDbContext db) : IFamilyAidReader
{
#pragma warning disable AMS0002 // the last aid date per family, org-wide by design: a date only, no amount or fund leaves.
    public async Task<IReadOnlyDictionary<Guid, DateOnly>> LastAidAsync(IReadOnlyCollection<Guid> familyIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. familyIds];
        return await db.FinancialTransactions
            .Where(t => t.PayeeFamilyId != null && ids.Contains(t.PayeeFamilyId.Value) && t.Type == TransactionType.Expense
                && t.Status == TransactionStatus.Approved && t.ReversedByTransactionId == null)
            .GroupBy(t => t.PayeeFamilyId!.Value).Select(g => new { g.Key, On = g.Max(t => t.Date) })
            .ToDictionaryAsync(x => x.Key, x => x.On, ct);
    }
#pragma warning restore AMS0002
}
