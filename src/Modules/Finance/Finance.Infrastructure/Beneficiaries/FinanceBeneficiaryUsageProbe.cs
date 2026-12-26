using Beneficiaries.Contracts;
using Finance.Domain.Enums;
using Finance.Domain.Parties;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Beneficiaries;

/// <summary>BS-A4: Finance's rows pointing at a beneficiary - transactions with it as payee, and
/// borrowers linked to it; every status. Org-wide by design: a delete must see every fund.
/// PTY rule 10: a family whose party account has movement (any <c>PartyLedger</c> row - insert-only, so history never
/// goes away) can't be deleted either; the usage names the account number («حساب أطراف PTY_…»).</summary>
internal sealed class FinanceFamilyUsageProbe(FinanceDbContext db) : IFamilyUsageProbe
{
#pragma warning disable AMS0002 // BS-A4: a beneficiary delete's usage count - org-wide by design, counts only (no row leaves).
    public async Task<IReadOnlyList<FamilyUsage>> CountAsync(Guid beneficiaryId, CancellationToken ct = default)
    {
        var party = await db.PartyAccounts.AsNoTracking()
            .Where(a => a.PartyType == PartyType.Family && a.PartyId == beneficiaryId)
            .Select(a => new { a.Number, Rows = db.PartyLedger.Count(e => e.PartyAccountId == a.Id) })
            .FirstOrDefaultAsync(ct);
        return
        [
            new("المالية", "مستندات صرف للمستفيد", await db.FinancialTransactions.CountAsync(t => t.PayeeFamilyId == beneficiaryId, ct),
                await db.FinancialTransactions.CountAsync(
                    t => t.PayeeFamilyId == beneficiaryId && (t.Status == TransactionStatus.Cancelled || t.Status == TransactionStatus.Rejected), ct)),
            new("المالية", "مقترضون", await db.Borrowers.CountAsync(b => b.FamilyId == beneficiaryId, ct)),
            new("المالية", party is null ? "حساب أطراف" : $"حساب أطراف {party.Number}", party?.Rows ?? 0),
        ];
    }
#pragma warning restore AMS0002
}
