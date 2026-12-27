using BuildingBlocks;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Transactions;

/// <summary>The date rule of a record that belongs to a fund and to no account, a loan's write-off.</summary>
internal static class FundPeriod
{
    /// <summary>No future date (400), and after the latest approved check of any account that holds the fund's money (409
    /// <c>Finance.PeriodReconciled</c>).</summary>
#pragma warning disable AMS0002 // the caller's fund is checked by its own handler; the date lock holds whoever made the count
    public static async Task<Result> CheckAsync(FinanceDbContext db, TimeProvider timeProvider, Guid fundId, DateOnly date, CancellationToken ct)
    {
        if (date > OrganizationCalendar.Today(timeProvider))
        {
            return Result.Failure(FinanceErrors.FutureDate);
        }

        DateOnly? locked = await db.Reconciliations.AsNoTracking()
            .Where(r => r.Status == ReconciliationStatus.Approved && db.MoneyLedger.Any(e => e.AccountId == r.AccountId && e.FundId == fundId))
            .MaxAsync(r => (DateOnly?)r.AsOfDate, ct);
        return locked is DateOnly d && date <= d ? Result.Failure(TransactionErrors.PeriodReconciled) : Result.Success();
    }
#pragma warning restore AMS0002
}
