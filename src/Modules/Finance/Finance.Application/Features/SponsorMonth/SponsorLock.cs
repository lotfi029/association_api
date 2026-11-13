using BuildingBlocks.Persistence;
using Finance.Domain.Enums;
using Finance.Domain.Sponsorships;
using Finance.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.SponsorMonth;

/// <summary>
/// RVF (H3): the per-sponsor key of the monthly model - <c>pg_advisory_xact_lock</c> through <see cref="AdvisoryLock"/>, taken
/// before any read of the sponsor's balance or a month's available amount by «تسجيل دفعة», «خصم من الرصيد», «إلغاء الحساب»
/// and the approval of a sponsor payment's reversal. Two such writes for one sponsor then run one after the other, so two
/// concurrent «خصم من الرصيد» can never both spend the same balance. Built like <c>KitchenReadinessLock</c>: the namespace tag
/// <c>0x5350</c> ("SP") in the high 16 bits, the supplier id's random tail (bytes 10-15) in the low 48. Lock order:
/// document → sponsor key → accounts. <b>Never change the derivation</b> once shipped.
/// </summary>
internal static class SponsorLock
{
    private const long NamespaceTag = 0x5350;

    public static long KeyFor(Guid supplierId)
    {
        Span<byte> bytes = stackalloc byte[16];
        supplierId.TryWriteBytes(bytes);

        long tail = 0;
        for (int i = 10; i < 16; i++)
        {
            tail = (tail << 8) | bytes[i];
        }

        return (NamespaceTag << 48) | tail;
    }

    public static Task AcquireAsync(FinanceDbContext db, Guid supplierId, CancellationToken ct) =>
        AdvisoryLock.AcquireXactAsync(db, [KeyFor(supplierId)], ct);
}

/// <summary>
/// RVF (H2, owner decision 2026-11-12): reversing a sponsor payment whose money «خصم من الرصيد» already used would leave the
/// sponsor's balance below zero and months paid by money that never came in. The reversal's approval cancels the newest
/// Balance credits (latest month first, then latest created) until the balance is back at zero or more; each carries the
/// note «أُلغي بعكس الدفعة …». The payment's own Payment-source credits stop counting by themselves (D-3). The balance is
/// the sponsor's across EVERY fund - it is his money, whichever fund a credit was stamped in. The caller holds the sponsor
/// key (<see cref="SponsorLock"/>).
/// </summary>
internal static class SponsorPaymentReversal
{
    public static string Note(string reversalNumber) => $"أُلغي بعكس الدفعة {reversalNumber}";

#pragma warning disable AMS0002 // org-wide sponsor balance: the caller already scoped the payment being reversed (RVF H2)
    public static async Task<List<SponsorMonthCredit>> CreditsToCancelAsync(
        FinanceDbContext db, Guid supplierId, Guid reversedPaymentId, bool tracked, CancellationToken ct)
    {
        decimal balance = await OrgWideBalanceAsync(db, supplierId, reversedPaymentId, ct);
        if (balance >= 0)
        {
            return [];
        }

        IQueryable<SponsorMonthCredit> candidates = db.SponsorMonthCredits
            .Where(c => c.SupplierId == supplierId && !c.IsCancelled && c.Source == SponsorCreditSource.Balance)
            .OrderByDescending(c => c.Month).ThenByDescending(c => c.CreatedAtUtc).ThenByDescending(c => c.Id);
        List<SponsorMonthCredit> all = tracked ? await candidates.ToListAsync(ct) : await candidates.AsNoTracking().ToListAsync(ct);
        List<SponsorMonthCredit> picked = [];
        foreach (SponsorMonthCredit credit in all)
        {
            if (balance >= 0)
            {
                break;
            }

            picked.Add(credit);
            balance += credit.Amount;
        }

        return picked;
    }

    /// <summary>RVF: the sponsor's balance across EVERY fund (counted payments − counted credits), optionally as if
    /// <paramref name="excludedPaymentId"/> no longer counted. The month reads show the caller's funds; a write that spends the
    /// balance checks this one, so a credit stamped in another fund is never missed.</summary>
    public static async Task<decimal> OrgWideBalanceAsync(FinanceDbContext db, Guid supplierId, Guid? excludedPaymentId, CancellationToken ct)
    {
        IQueryable<Guid> reversed = db.FinancialTransactions
            .Where(r => r.Type == TransactionType.Reversal && r.Status == TransactionStatus.Approved && r.ReversesTransactionId != null)
            .Select(r => r.ReversesTransactionId!.Value);
        IQueryable<Guid> countedPayments = db.FinancialTransactions
            .Where(t => t.IsSponsorPayment && t.Type == TransactionType.Income && t.SourceSupplierId == supplierId
                && t.Status == TransactionStatus.Approved && t.Id != excludedPaymentId && !reversed.Contains(t.Id))
            .Select(t => t.Id);

        decimal paid = await db.FinancialTransactions.Where(t => countedPayments.Contains(t.Id)).SumAsync(t => (decimal?)t.Amount, ct) ?? 0m;
        decimal credited = await db.SponsorMonthCredits
            .Where(c => c.SupplierId == supplierId && !c.IsCancelled
                && (c.Source != SponsorCreditSource.Payment || c.TransactionId != null && countedPayments.Contains(c.TransactionId.Value)))
            .SumAsync(c => (decimal?)c.Amount, ct) ?? 0m;
        return paid - credited;
    }
#pragma warning restore AMS0002
}

/// <summary>
/// RVF (review: back-dated changes strand credits): after a monthly sponsorship is amended down, paused, ended or cancelled,
/// a month can hold more credit than it now requires. The excess credits are cancelled (newest first) with a note, so their
/// money is back in the sponsor's balance - never left counted against a month that no longer needs it. Void credits (their
/// payment rejected, cancelled or reversed) are left alone; Pending ones count, since they will count once approved. Takes the
/// sponsor key; the caller already holds the sponsorship row lock (order: sponsorship row → sponsor key).
/// </summary>
internal static class SponsorCreditTrim
{
    public static string Note(string sponsorshipNumber) => $"أُلغي لأن الكفالة {sponsorshipNumber} تغيّرت ولم يعد الشهر يحتاجه";

#pragma warning disable AMS0002 // org-wide: the sponsor's months span every fund; the caller scoped the sponsorship it changed.
    public static async Task<int> TrimAsync(
        FinanceDbContext db, Guid supplierId, string sponsorshipNumber, Guid by, DateTime nowUtc, CancellationToken ct)
    {
        await SponsorLock.AcquireAsync(db, supplierId, ct);
        List<Infrastructure.Sponsorships.MonthlyRow> terms =
            await Infrastructure.Sponsorships.MonthlyTermsLoader.LoadAsync(db, db.Sponsorships.Where(s => s.SponsorSupplierId == supplierId), ct);
        List<SponsorMonthCredit> credits = await db.SponsorMonthCredits
            .Where(c => c.SupplierId == supplierId && !c.IsCancelled)
            .ToListAsync(ct);
        Guid[] txIds = [.. credits.Where(c => c.TransactionId != null).Select(c => c.TransactionId!.Value).Distinct()];
        HashSet<Guid> voidTx = [.. await db.FinancialTransactions
            .Where(t => txIds.Contains(t.Id)
                && (t.Status == TransactionStatus.Rejected || t.Status == TransactionStatus.Cancelled
                    || db.FinancialTransactions.Any(r => r.ReversesTransactionId == t.Id && r.Status == TransactionStatus.Approved)))
            .Select(t => t.Id).ToListAsync(ct)];

        int cancelled = 0;
        foreach (IGrouping<DateOnly, SponsorMonthCredit> month in credits
                     .Where(c => c.TransactionId is not Guid tx || !voidTx.Contains(tx))
                     .GroupBy(c => c.Month))
        {
            decimal required = terms.Sum(t => SponsorMonthRules.AmountIn(t.Terms, month.Key));
            decimal held = month.Sum(c => c.Amount);
            foreach (SponsorMonthCredit credit in month.OrderByDescending(c => c.CreatedAtUtc).ThenByDescending(c => c.Id))
            {
                if (held <= required)
                {
                    break;
                }

                Result r = credit.Cancel(by, nowUtc, Note(sponsorshipNumber));
                if (r.IsSuccess)
                {
                    held -= credit.Amount;
                    cancelled++;
                }
            }
        }

        if (cancelled > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        return cancelled;
    }
#pragma warning restore AMS0002
}
