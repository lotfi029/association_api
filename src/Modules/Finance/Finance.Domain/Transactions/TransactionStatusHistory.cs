using Finance.Domain.Enums;

namespace Finance.Domain.Transactions;

/// <summary>
/// Plan §1, table 6 - the readable approval trail of a <see cref="FinancialTransaction"/> (FR-51), on top of the audit
/// interceptor. Insert-only: the migration adds the trigger that refuses UPDATE, DELETE and TRUNCATE, like the ledger.
/// <see cref="FromStatus"/> is null for the creation row; a null <see cref="EmployeeId"/> means the system. Not an
/// <c>Entity</c>: it has no active flag and is never updated (the Kitchen <c>ProductionOrderStatusHistory</c> shape).
/// </summary>
internal sealed class TransactionStatusHistory
{
    private TransactionStatusHistory()
    {
    }

    private TransactionStatusHistory(
        Guid transactionId, TransactionStatus? fromStatus, TransactionStatus toStatus, Guid? employeeId, DateTime atUtc, string? reason)
    {
        Id = Guid.CreateVersion7();
        TransactionId = transactionId;
        FromStatus = fromStatus;
        ToStatus = toStatus;
        EmployeeId = employeeId;
        AtUtc = atUtc;
        Reason = reason;
    }

    public Guid Id { get; private set; }
    public Guid TransactionId { get; private set; }
    public TransactionStatus? FromStatus { get; private set; }
    public TransactionStatus ToStatus { get; private set; }
    public Guid? EmployeeId { get; private set; }
    public DateTime AtUtc { get; private set; }
    public string? Reason { get; private set; }

    public static TransactionStatusHistory Record(
        Guid transactionId, TransactionStatus? fromStatus, TransactionStatus toStatus, Guid? employeeId, DateTime atUtc, string? reason) =>
        new(transactionId, fromStatus, toStatus, employeeId, atUtc, reason);
}
