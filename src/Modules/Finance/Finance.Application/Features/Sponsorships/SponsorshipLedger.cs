using BuildingBlocks;
using BuildingBlocks.Persistence;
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
    Sponsorship sponsorship, List<SponsorshipInstallment> installments, List<SponsorshipAllocation> live, int graceDays)
{
    public Sponsorship Sponsorship { get; } = sponsorship;
    public List<SponsorshipInstallment> Installments { get; } = installments;
    public List<SponsorshipAllocation> Live { get; } = live;
    public int GraceDays { get; } = graceDays;

    public IEnumerable<OpenInstallment> Open =>
        Installments.Where(i => i.State == InstallmentState.Open && i.Remaining > 0)
            .Select(i => new OpenInstallment(i.Id, i.PeriodStart, i.DueDate, i.SeqNo, i.Remaining));

    /// <summary>«رصيد دائن» - live credit rows written before BS-A5 (O4). None is written any more (A6); old ones stay as
    /// history (decision 6), never applied again.</summary>
    public decimal Credit => Live.Where(a => a.IsCredit).Sum(a => a.Amount);

    public decimal OpenRemaining => Open.Sum(i => i.Remaining);
}

/// <summary>A payment's FIFO parts; <see cref="Unallocated"/> is what stays plain income (BS-A5).</summary>
internal sealed record PaymentPlan(IReadOnlyList<(Guid InstallmentId, decimal Amount)> Parts, decimal Unallocated);

/// <summary>
/// The money side of a sponsorship, in one place (D-FIN-16, O6, BS-A5): the row locks, FIFO allocation of an approved
/// payment over the periods that have started by its date, and un-allocation on its reversal. BS-A5 removed the
/// overpayment policy and the credit path: no credit row is written and none is applied.
/// <para>
/// <b>Lock order (S2, extended): document row → the sponsorship row → its installments → accounts.</b>
/// <see cref="LockAsync"/> takes the sponsorship row and then every installment row (by id) <c>FOR UPDATE</c>, and only then
/// reads them - the "reader after lock" rule, so a concurrent approval never works on a stale <c>PaidAmount</c>. The
/// payment approval (<c>TransactionApproval</c>) calls it after locking the document and before the account lock; Amend
/// and Resume (which have no document) start at the sponsorship row, and so does BS-A5's <c>SponsorshipScheduleJob</c>
/// (sponsorship row → installments by id, no document or account). Every path therefore takes the locks in the same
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
        int grace = await GraceDaysForAsync(db, sponsorship.SponsorSupplierId, ct);
        return new SponsorshipState(sponsorship, installments, live, grace);
    }

    /// <summary>O4: the sponsor's own grace days, else the global default in <c>fin.Settings</c> (BS-A9 D1a: 0 - late
    /// from the first day).</summary>
    public static async Task<int> GraceDaysForAsync(FinanceDbContext db, Guid supplierId, CancellationToken ct)
    {
        SponsorSettings? own = await db.SponsorSettings.AsNoTracking().FirstOrDefaultAsync(s => s.SupplierId == supplierId, ct);
        return own?.GraceDays ?? await FinanceSettingsReader.GetIntAsync(db, FinanceSettingKeys.SponsorshipGraceDays, 0, ct);
    }

    /// <summary>BS-A9 (D1): FIFO over every open installment - the started months first, then the coming ones (an advance).
    /// Never refused for its size: what is left beyond the generated schedule stays plain income (an open-ended, Active
    /// sponsorship first grows its schedule to absorb it - <c>SponsorshipScheduleExtender.ExtendToAbsorb</c>, D1b).</summary>
    public static PaymentPlan PlanPayment(SponsorshipState state, decimal amount)
    {
        (IReadOnlyList<(Guid InstallmentId, decimal Amount)> parts, decimal left) = SponsorshipAllocator.Allocate(state.Open, amount);
        return new PaymentPlan(parts, left);
    }

    public static void ApplyPayment(FinanceDbContext db, SponsorshipState state, Guid paymentId, PaymentPlan plan, DateOnly today, DateTime nowUtc)
    {
        foreach ((Guid installmentId, decimal amount) in plan.Parts)
        {
            Add(db, state, SponsorshipAllocation.Allocate(paymentId, state.Sponsorship.Id, installmentId, amount, nowUtc).ValueOrThrow());
            SponsorshipInstallment installment = state.Installments.Single(i => i.Id == installmentId);
            installment.SetPaid(installment.PaidAmount + amount).ThrowIfFailed();
        }

        // "Complete: automatic when every non-cancelled installment is paid and EndDate has passed". BS-A5: closed-ended
        // only - an open-ended sponsorship is completed by hand; and old credit no longer blocks it (no credit is applied).
        if (state.Sponsorship.Status == SponsorshipStatus.Active && state.Sponsorship.EndDate is DateOnly end && end < today && state.OpenRemaining == 0)
        {
            state.Sponsorship.Complete(null, nowUtc).ThrowIfFailed();
        }
    }

    /// <summary>A payment's reversal was approved: every live allocation of the payment (credit rows too) stops counting and
    /// the installments' <c>PaidAmount</c> goes down by exactly that. An automatically completed sponsorship is Active again.</summary>
    public static void Unallocate(SponsorshipState state, Guid paymentId, Guid reversalId, DateTime nowUtc)
    {
        foreach (SponsorshipAllocation a in state.Live.Where(a => a.TransactionId == paymentId).ToList())
        {
            a.Reverse(reversalId, nowUtc).ThrowIfFailed();
            state.Live.Remove(a);
            if (a.InstallmentId is Guid installmentId)
            {
                SponsorshipInstallment installment = state.Installments.Single(i => i.Id == installmentId);
                installment.SetPaid(installment.PaidAmount - a.Amount).ThrowIfFailed();
            }
        }

        if (state.Sponsorship.Status == SponsorshipStatus.Completed && state.Sponsorship.CompleteReason is null && state.OpenRemaining > 0)
        {
            state.Sponsorship.Reopen().ThrowIfFailed();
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

    private static void Add(FinanceDbContext db, SponsorshipState state, SponsorshipAllocation allocation)
    {
        db.SponsorshipAllocations.Add(allocation);
        state.Live.Add(allocation);
    }
}
