using Finance.Domain.Errors;
using SharedKernel;

namespace Finance.Domain.Transactions;

/// <summary>
/// Table <c>fin.TransactionFamilies</c>: one family a sponsorship order's expense pays, with its own amount - one row per order
/// line. These are names on the document only: <c>PartyLedgerWriter</c> never reads them (it plans from
/// <see cref="Finance.Domain.Parties.TransactionPartyLine"/>), so they change no party account. Written with the document and by
/// <c>fin.fill_transaction_families</c> (the migration and every start); insert-only (row + TRUNCATE trigger and
/// REVOKE). <see cref="OrderLineId"/> is a bare Guid into the sponsorship engine (no cross-schema FK), null when the
/// event named one family but not its lines.
/// </summary>
internal sealed class TransactionFamily
{
    private TransactionFamily()
    {
    }

    public Guid Id { get; private set; }
    public Guid TransactionId { get; private set; }
    public Guid FamilyId { get; private set; }
    public decimal Amount { get; private set; }
    public Guid? OrderLineId { get; private set; }

    /// <summary>The family's name on the day it was paid; null on a row written before names were kept.</summary>
    public string? NameAr { get; private set; }

    public static Result<TransactionFamily> Create(Guid transactionId, Guid familyId, decimal amount, Guid? orderLineId, string? nameAr)
    {
        if (transactionId == Guid.Empty || familyId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (amount <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new TransactionFamily
        {
            Id = Guid.CreateVersion7(),
            TransactionId = transactionId,
            FamilyId = familyId,
            Amount = amount,
            OrderLineId = orderLineId,
            NameAr = nameAr,
        };
    }
}
