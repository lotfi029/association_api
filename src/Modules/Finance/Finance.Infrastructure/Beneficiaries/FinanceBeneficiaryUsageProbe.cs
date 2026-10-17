using Beneficiaries.Contracts;
using Finance.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Beneficiaries;

/// <summary>BS-A4: Finance's rows pointing at a beneficiary - sponsorships, transactions with it as payee, and
/// borrowers linked to it; every status. Org-wide by design: a delete must see every fund.</summary>
internal sealed class FinanceBeneficiaryUsageProbe(FinanceDbContext db) : IBeneficiaryUsageProbe
{
#pragma warning disable AMS0002 // BS-A4: a beneficiary delete's usage count - org-wide by design, counts only (no row leaves).
    public async Task<IReadOnlyList<BeneficiaryUsage>> CountAsync(Guid beneficiaryId, CancellationToken ct = default) =>
    [
        new("المالية", "كفالات", await db.Sponsorships.CountAsync(s => s.BeneficiaryId == beneficiaryId, ct),
            await db.Sponsorships.CountAsync(s => s.BeneficiaryId == beneficiaryId && s.Status == SponsorshipStatus.Cancelled, ct)),
        new("المالية", "مصروفات للمستفيد", await db.FinancialTransactions.CountAsync(t => t.PayeeBeneficiaryId == beneficiaryId, ct),
            await db.FinancialTransactions.CountAsync(
                t => t.PayeeBeneficiaryId == beneficiaryId && (t.Status == TransactionStatus.Cancelled || t.Status == TransactionStatus.Rejected), ct)),
        new("المالية", "مقترضون", await db.Borrowers.CountAsync(b => b.BeneficiaryId == beneficiaryId, ct)),
    ];
#pragma warning restore AMS0002
}
