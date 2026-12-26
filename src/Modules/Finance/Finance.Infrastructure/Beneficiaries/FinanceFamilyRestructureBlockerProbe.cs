using Beneficiaries.Contracts;
using Finance.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Beneficiaries;

/// <summary>FAM-A4 (FAM-A0 R4/§6): what a merge would strand on the (then inactive) source family - an open loan (status
/// Draft through Active, owner decision; through the borrower's <c>FamilyId</c>) and payee documents still waiting
/// (Draft / PendingApproval). Org-wide by design: a merge must see every fund.</summary>
internal sealed class FinanceFamilyRestructureBlockerProbe(FinanceDbContext db) : IFamilyRestructureBlockerProbe
{
#pragma warning disable AMS0002 // FAM-A4: a family merge's blocker count - org-wide by design, counts only (no row leaves).
    public async Task<IReadOnlyList<FamilyRestructureBlocker>> CountAsync(Guid familyId, CancellationToken ct = default) =>
    [
        new(FamilyRestructureBlockerCodes.OpenLoan, "المالية", "قروض مفتوحة", await db.Loans.CountAsync(
            l => l.Status <= LoanStatus.Active && db.Borrowers.Any(b => b.Id == l.BorrowerId && b.FamilyId == familyId), ct)),
        new("pendingPayee", "المالية", "مستندات صرف للمستفيد لم تُرحّل", await db.FinancialTransactions.CountAsync(
            t => t.PayeeFamilyId == familyId && (t.Status == TransactionStatus.Draft || t.Status == TransactionStatus.PendingApproval), ct)),
    ];
#pragma warning restore AMS0002
}
