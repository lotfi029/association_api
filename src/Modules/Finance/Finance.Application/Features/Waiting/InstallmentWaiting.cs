using Finance.Application.Features.Loans;
using Finance.Contracts;
using Finance.Domain.Enums;
using Finance.Domain.Loans;
using Finance.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Days;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Finance.Application.Features.Waiting;

/// <summary>Kind 29: the installments of «المطلوب الآن» in the loans (<see cref="LoanMath.DueNow"/>), each by its borrower. One is late after
/// the grace days of the loans; until then it is still the one that was told as near.</summary>
internal sealed class InstallmentWaiting(FinanceDbContext db, INotificationDays notificationDays, TimeProvider timeProvider) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [FinanceKinds.Installment];

    public bool IsMorning => true;

#pragma warning disable AMS0002 // nobody is asking: each record is told only to who reaches its fund (WaitingRecord.FundId)
    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        (DateOnly today, int grace) = await LoanReadModel.ClockAsync(db, timeProvider, ct);
        int soonDays = await notificationDays.GetAsync(FinanceKinds.Installment, ct);
        var loans = await db.Loans.AsNoTracking().Where(l => l.Status == LoanStatus.Active)
            .Join(db.Borrowers, l => l.BorrowerId, b => b.Id, (l, b) => new { Loan = l, b.FullName })
            .ToListAsync(ct);
        var installments = (await db.LoanInstallments.AsNoTracking()
                .Where(i => db.Loans.Any(l => l.Id == i.LoanId && l.Status == LoanStatus.Active))
                .Select(i => new { i.Id, i.LoanId, i.SeqNo, i.DueDate, i.Amount, i.PaidAmount })
                .ToListAsync(ct))
            .ToLookup(i => i.LoanId);

        return
        [
            .. from row in loans
               let ids = installments[row.Loan.Id].ToDictionary(i => i.SeqNo, i => i.Id)
               let schedule = installments[row.Loan.Id].Select(i => new LoanScheduleRow(i.SeqNo, i.DueDate, i.Amount, i.PaidAmount)).ToList()
               where schedule.Count > 0
               let figures = LoanMath.Compute(LoanReadModel.Terms(row.Loan), schedule, 0, today, grace)
               from due in LoanMath.DueNow(row.Loan.Status, figures, schedule, today, soonDays)
               select new WaitingRecord(
                   FinanceKinds.Installment, ids[due.SeqNo], row.FullName, [FinancePermissions.Loans.Collect], due.DueDate,
                   due.IsLate ? WaitingStage.Late : WaitingStage.Before, due.IsLate ? null : soonDays)
               {
                   OpensId = row.Loan.Id,
                   FundId = row.Loan.FundId,
               },
        ];
    }
#pragma warning restore AMS0002
}
