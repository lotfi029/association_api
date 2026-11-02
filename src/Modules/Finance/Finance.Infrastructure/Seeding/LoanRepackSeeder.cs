using BuildingBlocks.Persistence;
using Finance.Domain.Enums;
using Finance.Domain.Loans;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Finance.Infrastructure.Seeding;

/// <summary>
/// R2-FIX-1 (I-2): a loan whose installments are not a filled prefix - a hole left by a collection reversal approved before
/// the re-pack existed (<c>fin_loan_check.sql</c> «prefix») - is re-packed once with the same rule (<see cref="LoanRepack"/>),
/// marked with the collection reversal that caused it (the loan's latest approved one). A correction, not a deletion
/// (BR-007): the old rows stay, reversed. Runs on every boot and is idempotent - a database without a hole (production,
/// a fresh database) is read once and left unchanged. System-authored at startup with no caller to scope (the
/// <c>FinanceSeeder</c> shape), hence the AMS0002 pragma - listed in CLAUDE.md.
/// <para>R2-FIX-2 (F-4): every repair and every skipped hole is logged at Warning with the loan number (and the cause
/// reversal's number), and one Information line sums the pass up - the operator's record of what the first boot changed.</para>
/// </summary>
internal static class LoanRepackSeeder
{
#pragma warning disable AMS0002 // system-authored startup repair across every fund - see class doc comment
    public static async Task SeedAsync(FinanceDbContext db, TimeProvider timeProvider, ILogger logger, CancellationToken ct)
    {
        List<Guid> holes = await db.LoanInstallments.AsNoTracking()
            .Where(i => i.PaidAmount < i.Amount
                && db.LoanInstallments.Any(n => n.LoanId == i.LoanId && n.SeqNo > i.SeqNo && n.PaidAmount > 0))
            .Select(i => i.LoanId).Distinct().ToListAsync(ct);
        if (holes.Count == 0)
        {
            logger.LogInformation("Loan re-pack: no loan with an installment hole - nothing to repair.");
            return;
        }

        Dictionary<Guid, string> loanNumbers = await db.Loans.AsNoTracking().Where(l => holes.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, l => l.Number, ct);
        int repaired = 0;

        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        foreach (Guid loanId in holes)
        {
            Guid? cause = await db.FinancialTransactions.AsNoTracking()
                .Where(r => r.Type == TransactionType.Reversal && r.Status == TransactionStatus.Approved
                    && db.FinancialTransactions.Any(o => o.Id == r.ReversesTransactionId && o.LoanId == loanId && o.Type == TransactionType.Income))
                .OrderByDescending(r => r.ApprovedAtUtc).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct);
            string loanNumber = loanNumbers.GetValueOrDefault(loanId, loanId.ToString());
            if (cause is not Guid causeId)
            {
                logger.LogWarning("Loan re-pack: loan {LoanNumber} has an installment hole but no approved collection reversal - skipped, not repaired.", loanNumber);
                continue;
            }

            List<LoanInstallment> installments = await db.LoanInstallments.Where(i => i.LoanId == loanId).OrderBy(i => i.SeqNo).ToListAsync(ct);
            List<LoanAllocation> live = await db.LoanAllocations.Where(a => a.LoanId == loanId && !a.IsReversed).ToListAsync(ct);
            Guid[] documents = [.. live.Where(a => a.TransactionId is not null).Select(a => a.TransactionId!.Value).Distinct()];
            var order = (await db.FinancialTransactions.AsNoTracking()
                    .Where(t => documents.Contains(t.Id)).Select(t => new { t.Id, t.ApprovedAtUtc, t.Number }).ToListAsync(ct))
                .ToDictionary(t => t.Id, t => (t.ApprovedAtUtc, t.Number));
            IReadOnlyList<LoanAllocation>? relaid = LoanRepack.Apply(installments, live, order, causeId, now).ValueOrThrow();
            string causeNumber = await db.FinancialTransactions.AsNoTracking().Where(t => t.Id == causeId).Select(t => t.Number).FirstAsync(ct);
            if (relaid is null)
            {
                logger.LogWarning("Loan re-pack: loan {LoanNumber} has an installment hole but re-packing it changes nothing (cause {CauseNumber}) - skipped.", loanNumber, causeNumber);
                continue;
            }

            db.AddRange(relaid);
            repaired++;
            logger.LogWarning(
                "Loan re-pack: loan {LoanNumber} repaired - {Reversed} allocation rows reversed and {Inserted} re-inserted, marked with collection reversal {CauseNumber}.",
                loanNumber, live.Count(a => a.IsReversed), relaid.Count, causeNumber);
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Loan re-pack: {Holes} loans with an installment hole, {Repaired} repaired, {Skipped} skipped.", holes.Count, repaired, holes.Count - repaired);
    }
#pragma warning restore AMS0002
}
