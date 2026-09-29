using SharedKernel;

namespace Finance.Domain.Sponsorships;

/// <summary>
/// Plan §1, table 10. A part of an approved sponsorship payment (an Income <c>FinancialTransaction</c>) applied to one
/// installment - or, with <see cref="InstallmentId"/> null, kept as <b>credit</b> on the sponsorship (O4, overpayment
/// policy Credit), reported as «رصيد دائن».
/// <para>
/// A row stops counting when <see cref="IsReversed"/> is set. That happens in two ways: the payment itself was reversed
/// (<see cref="ReversedByTransactionId"/> = the reversal), or a credit row was re-applied to installments on an Amend or a
/// Resume (<see cref="ReversedByTransactionId"/> null; the re-applied parts are new rows with the same
/// <see cref="TransactionId"/>). So for every approved payment, the sum of its non-reversed rows equals its amount, and
/// every installment's <c>PaidAmount</c> equals the sum of the non-reversed rows pointing at it
/// (<c>fin_sponsorship_check.sql</c>).
/// </para>
/// </summary>
internal sealed class SponsorshipAllocation : Entity, IAuditable
{
    private SponsorshipAllocation()
    {
    }

    public Guid TransactionId { get; private set; }
    public Guid SponsorshipId { get; private set; }
    public Guid? InstallmentId { get; private set; }
    public decimal Amount { get; private set; }
    public DateTime AllocatedAtUtc { get; private set; }
    public bool IsReversed { get; private set; }
    public Guid? ReversedByTransactionId { get; private set; }
    public DateTime? ReversedAtUtc { get; private set; }

    public bool IsCredit => InstallmentId is null;

    public static SponsorshipAllocation Allocate(Guid transactionId, Guid sponsorshipId, Guid? installmentId, decimal amount, DateTime nowUtc)
    {
        if (amount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), "An allocation is positive.");
        }

        return new SponsorshipAllocation
        {
            TransactionId = transactionId,
            SponsorshipId = sponsorshipId,
            InstallmentId = installmentId,
            Amount = amount,
            AllocatedAtUtc = nowUtc,
        };
    }

    /// <summary><paramref name="reversalId"/> null: a credit row re-applied to installments (see the class comment).</summary>
    public void Reverse(Guid? reversalId, DateTime nowUtc)
    {
        if (IsReversed)
        {
            throw new InvalidOperationException("The allocation is already reversed.");
        }

        IsReversed = true;
        ReversedByTransactionId = reversalId;
        ReversedAtUtc = nowUtc;
    }
}
