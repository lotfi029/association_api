using Finance.Domain.Transactions;
using Finance.Infrastructure;
using SharedKernel;

namespace Finance.Application.Features.Transactions;

/// <summary>FR-51: the one writer of <see cref="TransactionStatusHistory"/> - every status change of a
/// <see cref="FinancialTransaction"/> (creation included) raises <see cref="TransactionStatusChanged"/>, and this handler
/// stages the row inside the same transaction (the dispatcher saves it). Works the same for commands and for inbox
/// handlers (a system change carries a null employee).</summary>
internal sealed class TransactionStatusHistoryHandler(FinanceDbContext db, TimeProvider timeProvider) : IDomainEventHandler<TransactionStatusChanged>
{
    public Task Handle(TransactionStatusChanged domainEvent, CancellationToken ct)
    {
        db.TransactionStatusHistory.Add(TransactionStatusHistory.Record(
            domainEvent.TransactionId, domainEvent.FromStatus, domainEvent.ToStatus, domainEvent.EmployeeId,
            timeProvider.GetUtcNow().UtcDateTime, domainEvent.Reason));
        return Task.CompletedTask;
    }
}
