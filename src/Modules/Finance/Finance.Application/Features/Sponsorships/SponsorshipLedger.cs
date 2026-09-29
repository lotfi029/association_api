using BuildingBlocks;
using Finance.Contracts;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Settings;
using Finance.Domain.Sponsorships;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Sponsorships;

/// <summary>A sponsorship, its installments and its live allocations, loaded under its row locks.</summary>
internal sealed class SponsorshipState(
    Sponsorship sponsorship, List<SponsorshipInstallment> installments, List<SponsorshipAllocation> live, OverpaymentPolicy policy, int graceDays)
{
    public Sponsorship Sponsorship { get; } = sponsorship;
    public List<SponsorshipInstallment> Installments { get; } = installments;
    public List<SponsorshipAllocation> Live { get; } = live;
    public OverpaymentPolicy Policy { get; } = policy;
    public int GraceDays { get; } = graceDays;

    public IEnumerable<OpenInstallment> Open =>
        Installments.Where(i => i.State == InstallmentState.Open && i.Remaining > 0).Select(i => new OpenInstallment(i.Id, i.DueDate, i.SeqNo, i.Remaining));

    /// <summary>«رصيد دائن» - the live credit rows (O4).</summary>
    public decimal Credit => Live.Where(a => a.IsCredit).Sum(a => a.Amount);

    public decimal OpenRemaining => Open.Sum(i => i.Remaining);
}

/// <summary>A payment's FIFO parts and its leftover (credit).</summary>
internal sealed record PaymentPlan(IReadOnlyList<(Guid InstallmentId, decimal Amount)> Parts, decimal Credit);

/// <summary>
/// The money side of a sponsorship, in one place (D-FIN-16, O4, O6, R7): the row locks, FIFO allocation of an approved
/// payment, un-allocation on its reversal, and applying credit when installments open (Amend, Resume).
/// <para>
/// <b>Lock order (S2, extended): document row → the sponsorship row → its installments → accounts.</b>
/// <see cref="LockAsync"/> takes the sponsorship row and then every installment row (by id) <c>FOR UPDATE</c>, and only then
/// reads them - the "reader after lock" rule, so a concurrent approval never works on a stale <c>PaidAmount</c>. The
/// payment approval (<c>TransactionApproval</c>) calls it after locking the document and before the account lock; Amend
/// and Resume (which have no document) start at the sponsorship row. Every path therefore takes the locks in the same
/// order, and none can wait on another in reverse.
/// </para>
/// </summary>
internal static class SponsorshipLedger
{
    public static async Task<SponsorshipState?> LockAsync(FinanceDbContext db, IFundContext fundContext, Guid sponsorshipId, CancellationToken ct)
    {
        await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"Sponsorships\" WHERE \"Id\" = {sponsorshipId} FOR UPDATE").ToListAsync(ct);
        await db.Database
            .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"SponsorshipInstallments\" WHERE \"SponsorshipId\" = {sponsorshipId} ORDER BY \"Id\" FOR UPDATE")
            .ToListAsync(ct);

        Sponsorship? sponsorship = await db.Sponsorships.ApplyFundScope(fundContext).FirstOrDefaultAsync(s => s.Id == sponsorshipId, ct);
        if (sponsorship is null)
        {
            return null;
        }

        List<SponsorshipInstallment> installments = await db.SponsorshipInstallments.Where(i => i.SponsorshipId == sponsorshipId).ToListAsync(ct);
        List<SponsorshipAllocation> live = await db.SponsorshipAllocations.Where(a => a.SponsorshipId == sponsorshipId && !a.IsReversed).ToListAsync(ct);
        (int grace, OverpaymentPolicy policy) = await SettingsForAsync(db, sponsorship.SponsorSupplierId, ct);
        return new SponsorshipState(sponsorship, installments, live, policy, grace);
    }

    /// <summary>O4: the sponsor's own grace days and overpayment policy, else the global defaults in <c>fin.Settings</c>.</summary>
    public static async Task<(int GraceDays, OverpaymentPolicy Policy)> SettingsForAsync(FinanceDbContext db, Guid supplierId, CancellationToken ct)
    {
        SponsorSettings? own = await db.SponsorSettings.AsNoTracking().FirstOrDefaultAsync(s => s.SupplierId == supplierId, ct);
        if (own is not null)
        {
            return (own.GraceDays, own.OverpaymentPolicy);
        }

        return (await FinanceSettingsReader.GetIntAsync(db, FinanceSettingKeys.SponsorshipGraceDays, 7, ct),
            await FinanceSettingsReader.GetEnumAsync(db, FinanceSettingKeys.SponsorshipOverpaymentPolicy, OverpaymentPolicy.Reject, ct));
    }

    /// <summary>FIFO over the open installments. Under Reject, a leftover is 409 <c>Sponsorship.Overpaid</c> (re-checked here
    /// at approval, under the locks); under Credit it becomes a credit row.</summary>
    public static Result<PaymentPlan> PlanPayment(SponsorshipState state, decimal amount)
    {
        (IReadOnlyList<(Guid InstallmentId, decimal Amount)> parts, decimal left) = SponsorshipAllocator.Allocate(state.Open, amount);
        if (left > 0 && state.Policy == OverpaymentPolicy.Reject)
        {
            return Result.Failure<PaymentPlan>(SponsorshipErrors.Overpaid);
        }

        return Result.Success(new PaymentPlan(parts, left));
    }

    public static void ApplyPayment(FinanceDbContext db, SponsorshipState state, Guid paymentId, PaymentPlan plan, DateOnly today, DateTime nowUtc)
    {
        foreach ((Guid installmentId, decimal amount) in plan.Parts)
        {
            Add(db, state, SponsorshipAllocation.Allocate(paymentId, state.Sponsorship.Id, installmentId, amount, nowUtc));
            SponsorshipInstallment installment = state.Installments.Single(i => i.Id == installmentId);
            installment.SetPaid(installment.PaidAmount + amount);
        }

        if (plan.Credit > 0)
        {
            Add(db, state, SponsorshipAllocation.Allocate(paymentId, state.Sponsorship.Id, null, plan.Credit, nowUtc));
        }

        // "Complete: automatic when every non-cancelled installment is paid and EndDate has passed" - not while credit
        // remains (R7 default: completion with credit is a manual, explicit waiver).
        if (state.Sponsorship.Status == SponsorshipStatus.Active && state.Sponsorship.EndDate < today && state.OpenRemaining == 0 && state.Credit == 0)
        {
            state.Sponsorship.Complete(null, nowUtc);
        }
    }

    /// <summary>A payment's reversal was approved: every live allocation of the payment (credit rows too) stops counting and
    /// the installments' <c>PaidAmount</c> goes down by exactly that. An automatically completed sponsorship is Active again.</summary>
    public static void Unallocate(SponsorshipState state, Guid paymentId, Guid reversalId, DateTime nowUtc)
    {
        foreach (SponsorshipAllocation a in state.Live.Where(a => a.TransactionId == paymentId).ToList())
        {
            a.Reverse(reversalId, nowUtc);
            state.Live.Remove(a);
            if (a.InstallmentId is Guid installmentId)
            {
                SponsorshipInstallment installment = state.Installments.Single(i => i.Id == installmentId);
                installment.SetPaid(installment.PaidAmount - a.Amount);
            }
        }

        if (state.Sponsorship.Status == SponsorshipStatus.Completed && state.Sponsorship.CompleteReason is null && state.OpenRemaining > 0)
        {
            state.Sponsorship.Reopen();
        }

        // FIN-FIX-1 (C1b): what the reversal un-paid on a Suspended or Cancelled sponsorship is parked, not left Open.
        ParkUnpaid(state);
    }

    /// <summary>
    /// FIN-FIX-1 (C1/C1b), the one place the "park" rule lives - Suspend, Cancel and <see cref="Unallocate"/> call it.
    /// A not-fully-paid installment (partly paid included) in the range stops being expected (O6) and keeps its
    /// <c>PaidAmount</c>, so its paid part stays "expected and met" and only the unpaid rest drops out. A fully paid one
    /// stays <c>Open</c>.
    /// <list type="bullet">
    /// <item>Suspended: every <c>Open</c> one due on or after <c>SuspendedFrom</c> → <c>Suspended</c> (Resume re-opens them).</item>
    /// <item>Cancelled: every <c>Open</c> or <c>Suspended</c> one due after the local date of <c>CancelledAtUtc</c> →
    /// <c>Cancelled</c> (a suspended sponsorship's future periods too, as before FIN-FIX-1).</item>
    /// </list>
    /// The cut-offs are the sponsorship's own stored dates, so a later call (a payment reversed afterwards) uses the same
    /// one the action did. Any other status: nothing. Touches only the installments <see cref="LockAsync"/> locked.
    /// </summary>
    public static void ParkUnpaid(SponsorshipState state)
    {
        Sponsorship s = state.Sponsorship;
        if (s.Status == SponsorshipStatus.Suspended && s.SuspendedFrom is DateOnly from)
        {
            foreach (SponsorshipInstallment i in state.Installments.Where(i => i.State == InstallmentState.Open && i.PaidAmount < i.ExpectedAmount && i.DueDate >= from))
            {
                i.Suspend();
            }
        }
        else if (s.Status == SponsorshipStatus.Cancelled && s.CancelledAtUtc is DateTime cancelledAt)
        {
            DateOnly cutOff = OrganizationCalendar.ToLocalDate(new DateTimeOffset(DateTime.SpecifyKind(cancelledAt, DateTimeKind.Utc)));
            foreach (SponsorshipInstallment i in state.Installments.Where(i =>
                         i.State is InstallmentState.Open or InstallmentState.Suspended && i.PaidAmount < i.ExpectedAmount && i.DueDate > cutOff))
            {
                i.Cancel();
            }
        }
    }

    /// <summary>
    /// O4/R7: applies the live credit, oldest first, FIFO over the open installments - after an Amend adds or raises
    /// installments and after a Resume reopens them. A credit row that is (partly) used stops counting; its used parts become
    /// installment rows and its rest a new credit row, all with the SAME payment id, so each payment's live rows still add
    /// up to its amount (<c>fin_sponsorship_check.sql</c>).
    /// </summary>
    public static void ApplyCredit(FinanceDbContext db, SponsorshipState state, DateTime nowUtc)
    {
        foreach (SponsorshipAllocation credit in state.Live.Where(a => a.IsCredit).OrderBy(a => a.AllocatedAtUtc).ThenBy(a => a.Id).ToList())
        {
            (IReadOnlyList<(Guid InstallmentId, decimal Amount)> parts, decimal left) = SponsorshipAllocator.Allocate(state.Open, credit.Amount);
            if (parts.Count == 0)
            {
                break;
            }

            credit.Reverse(null, nowUtc);
            state.Live.Remove(credit);
            foreach ((Guid installmentId, decimal amount) in parts)
            {
                Add(db, state, SponsorshipAllocation.Allocate(credit.TransactionId, state.Sponsorship.Id, installmentId, amount, nowUtc));
                SponsorshipInstallment installment = state.Installments.Single(i => i.Id == installmentId);
                installment.SetPaid(installment.PaidAmount + amount);
            }

            if (left > 0)
            {
                Add(db, state, SponsorshipAllocation.Allocate(credit.TransactionId, state.Sponsorship.Id, null, left, nowUtc));
            }
        }
    }

    private static void Add(FinanceDbContext db, SponsorshipState state, SponsorshipAllocation allocation)
    {
        db.SponsorshipAllocations.Add(allocation);
        state.Live.Add(allocation);
    }
}
