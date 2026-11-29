using Beneficiaries.Contracts;
using Finance.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Beneficiaries;

/// <summary>BS-A4: Finance's rows pointing at a beneficiary - sponsorships, transactions with it as payee, and
/// borrowers linked to it; every status. Org-wide by design: a delete must see every fund.</summary>
internal sealed class FinanceFamilyUsageProbe(FinanceDbContext db) : IFamilyUsageProbe
{
#pragma warning disable AMS0002 // BS-A4: a beneficiary delete's usage count - org-wide by design, counts only (no row leaves).
    public async Task<IReadOnlyList<FamilyUsage>> CountAsync(Guid beneficiaryId, CancellationToken ct = default) =>
    [
        new("المالية", "كفالات", await db.Sponsorships.CountAsync(s => s.FamilyId == beneficiaryId, ct),
            await db.Sponsorships.CountAsync(s => s.FamilyId == beneficiaryId && s.Status == SponsorshipStatus.Cancelled, ct)),
        new("المالية", "مصروفات للمستفيد", await db.FinancialTransactions.CountAsync(t => t.PayeeFamilyId == beneficiaryId, ct),
            await db.FinancialTransactions.CountAsync(
                t => t.PayeeFamilyId == beneficiaryId && (t.Status == TransactionStatus.Cancelled || t.Status == TransactionStatus.Rejected), ct)),
        new("المالية", "مقترضون", await db.Borrowers.CountAsync(b => b.FamilyId == beneficiaryId, ct)),
        new("المالية", "تسجيلات في برامج", await db.ProgramEnrollments.CountAsync(e => e.FamilyId == beneficiaryId && e.SponsorshipId == null, ct),
            await db.ProgramEnrollments.CountAsync(e => e.FamilyId == beneficiaryId && e.SponsorshipId == null && e.Status == Domain.Programs.EnrollmentStatus.Exited, ct)),
    ];
#pragma warning restore AMS0002
}
