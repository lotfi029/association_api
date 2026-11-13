using BuildingBlocks;
using Finance.Domain.Errors;
using Finance.Domain.Sponsorships;
using Finance.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.SponsorMonth;

/// <summary>
/// SPM (plan §4.3, D-7, M4): the month-based actions of a Monthly sponsorship, called by the existing amend / suspend /
/// resume / cancel / complete handlers when the sponsorship is Model 2 (the legacy installment logic is never run for it).
/// None of them changes a need line's status (R5). The caller already holds the sponsorship row lock.
/// </summary>
internal static class MonthlyLifecycle
{
    public static async Task<Result> AmendAsync(
        FinanceDbContext db, Sponsorship s, decimal amount, DateOnly fromDate, Guid by, TimeProvider clock, CancellationToken ct)
    {
        DateOnly month = SponsorMonthRules.MonthOf(fromDate);
        Result r = s.AmendMonthly(amount, month);
        if (r.IsFailure)
        {
            return r;
        }

        SponsorshipAmount? same = await db.SponsorshipAmounts.FirstOrDefaultAsync(a => a.SponsorshipId == s.Id && a.FromMonth == month, ct);
        if (same is not null)
        {
            same.Set(amount);
        }
        else
        {
            db.SponsorshipAmounts.Add(SponsorshipAmount.Create(s.Id, month, amount, by, clock.GetUtcNow().UtcDateTime));
        }

        await db.SaveChangesAsync(ct);
        await SponsorCreditTrim.TrimAsync(db, s.SponsorSupplierId, s.Number, by, clock.GetUtcNow().UtcDateTime, ct); // RVF
        return Result.Success();
    }

    public static async Task<Result> PauseAsync(FinanceDbContext db, Sponsorship s, DateOnly fromDate, Guid by, TimeProvider clock, CancellationToken ct)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        Result r = s.PauseMonthly(fromDate, now);
        if (r.IsFailure)
        {
            return r;
        }

        db.SponsorshipPauses.Add(SponsorshipPause.Open(s.Id, fromDate, by, now));
        await db.SaveChangesAsync(ct);
        await SponsorCreditTrim.TrimAsync(db, s.SponsorSupplierId, s.Number, by, now, ct); // RVF
        return Result.Success();
    }

    /// <summary>Counted again from <paramref name="month"/>: the open pause ends the month before. A pause that never took
    /// effect (it starts on or after the resume month) is removed - it never paused anything (a recorded BR-007 exception,
    /// like an override reset: an un-applied record).</summary>
    public static async Task<Result> ResumeAsync(FinanceDbContext db, Sponsorship s, DateOnly month, CancellationToken ct)
    {
        Result r = s.ResumeMonthly();
        if (r.IsFailure)
        {
            return r;
        }

        SponsorshipPause? open = await db.SponsorshipPauses.Where(p => p.SponsorshipId == s.Id && p.ToMonth == null)
            .OrderByDescending(p => p.FromMonth).FirstOrDefaultAsync(ct);
        if (open is not null)
        {
            if (SponsorMonthRules.MonthOf(month) <= open.FromMonth)
            {
                db.SponsorshipPauses.Remove(open);
            }
            else
            {
                Result closed = open.Close(month);
                if (closed.IsFailure)
                {
                    return closed;
                }
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public static async Task<Result> EndAsync(
        FinanceDbContext db, Sponsorship s, string? reason, DateOnly lastMonth, Guid by, TimeProvider clock, CancellationToken ct)
    {
        Result r = s.EndMonthly(lastMonth, reason, clock.GetUtcNow().UtcDateTime);
        if (r.IsFailure)
        {
            return r;
        }

        await db.SaveChangesAsync(ct);
        await SponsorCreditTrim.TrimAsync(db, s.SponsorSupplierId, s.Number, by, clock.GetUtcNow().UtcDateTime, ct); // RVF
        return Result.Success();
    }

    public static async Task<Result> CancelAsync(
        FinanceDbContext db, Sponsorship s, string reason, DateOnly lastMonth, Guid by, TimeProvider clock, CancellationToken ct)
    {
        Result r = s.CancelMonthly(reason, lastMonth, clock.GetUtcNow().UtcDateTime);
        if (r.IsFailure)
        {
            return r;
        }

        await db.SaveChangesAsync(ct);
        await SponsorCreditTrim.TrimAsync(db, s.SponsorSupplierId, s.Number, by, clock.GetUtcNow().UtcDateTime, ct); // RVF
        return Result.Success();
    }

    public static DateOnly Today(TimeProvider clock) => OrganizationCalendar.Today(clock);
}
