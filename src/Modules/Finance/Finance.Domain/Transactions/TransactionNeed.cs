using Finance.Domain.Errors;
using SharedKernel;

namespace Finance.Domain.Transactions;

/// <summary>NWF N3 (03-schema): one need an expense pays for, with the amount it took from that need. Written only by the
/// from-needs press; insert-only (the migration's row + TRUNCATE trigger and REVOKE). The need is a bare Guid into
/// Beneficiaries (no cross-schema FK).</summary>
internal sealed class TransactionNeed : Entity, IAuditable
{
    private TransactionNeed()
    {
    }

    public Guid TransactionId { get; private set; }
    public Guid NeedId { get; private set; }
    public decimal Amount { get; private set; }
    public Guid? CreatedByEmployeeId { get; private set; }

    public static Result<TransactionNeed> Create(Guid transactionId, Guid needId, decimal amount, Guid? createdByEmployeeId)
    {
        if (transactionId == Guid.Empty || needId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (amount <= 0 || decimal.Round(amount, 2) != amount)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new TransactionNeed
        {
            TransactionId = transactionId,
            NeedId = needId,
            Amount = amount,
            CreatedByEmployeeId = createdByEmployeeId,
        };
    }
}
