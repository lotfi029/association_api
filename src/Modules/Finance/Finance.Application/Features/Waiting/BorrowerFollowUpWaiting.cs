using BuildingBlocks;
using Finance.Contracts;
using Finance.Domain.Contacts;
using Finance.Domain.Enums;
using Finance.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Finance.Application.Features.Waiting;

/// <summary>Kind 30: the follow-up days that came, each for the person who set it, while they may still
/// collect. Nothing marks a follow-up as done, so it is decided from
/// what is stored: the last contact of a loan holds the day that stands. A later contact, whoever made it, ends it, and so does the end of
/// the loan (paid, written off or cancelled).</summary>
internal sealed class BorrowerFollowUpWaiting(FinanceDbContext db, TimeProvider timeProvider) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [FinanceKinds.BorrowerFollowUp];

    public bool IsMorning => true;

#pragma warning disable AMS0002 // nobody is asking: each record is told only to who reaches its fund (WaitingRecord.FundId)
    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        IQueryable<ContactLog> contacts = db.ContactLog.AsNoTracking();
        var due = await contacts
            .Where(c => c.FollowUpOn != null && c.FollowUpOn <= today
                && !contacts.Any(later => later.LoanId == c.LoanId && later.ContactedAtUtc > c.ContactedAtUtc))
            .Join(
                db.Loans
                    .Where(l => l.Status != LoanStatus.Paid && l.Status != LoanStatus.WrittenOff && l.Status != LoanStatus.Cancelled),
                c => c.LoanId, l => l.Id, (c, l) => new { c.ContactedBy, c.FollowUpOn, l.Id, l.BorrowerId, l.FundId })
            .Join(db.Borrowers, x => x.BorrowerId, b => b.Id, (x, b) => new { x.ContactedBy, x.FollowUpOn, x.Id, x.FundId, b.FullName })
            .ToListAsync(ct);
        return
        [
            .. due.Select(x => new WaitingRecord(FinanceKinds.BorrowerFollowUp, x.Id, x.FullName, [FinancePermissions.Loans.Collect], x.FollowUpOn)
            {
                OnlyEmployeeId = x.ContactedBy,
                FundId = x.FundId,
            }),
        ];
    }
#pragma warning restore AMS0002
}
