using Finance.Domain.Errors;
using SharedKernel;

namespace Finance.Domain.Loans;

/// <summary>
/// «إعفاء» (association_docs#140): what was still owed on a loan and was given up, in one step from the loan itself - the
/// amount, the date, the reason, the optional file and who did it. It never writes <c>MoneyLedger</c>: no cash moves.
/// Insert-only, like <c>ContactLog</c>: taking it back is a row of its own (<see cref="LoanWriteOffReversal"/>), never an
/// update. A loan has at most one write-off without a reversal (the trigger <c>trg_loan_write_offs_one_live</c>), and that
/// one equals the loan's <see cref="Loan.WrittenOffAmount"/> (<c>fin_loan_check.sql</c>).
/// </summary>
internal sealed class LoanWriteOff
{
    private LoanWriteOff()
    {
    }

    public Guid Id { get; private set; }
    public Guid LoanId { get; private set; }
    public decimal Amount { get; private set; }
    public DateOnly Date { get; private set; }
    public string Reason { get; private set; } = null!;
    public string? AttachmentPath { get; private set; }
    public string? AttachmentFileName { get; private set; }
    public string? AttachmentContentType { get; private set; }
    public Guid WrittenOffBy { get; private set; }
    public DateTime WrittenOffAtUtc { get; private set; }

    /// <summary>The simple entry (E5 «إعفاء») this was copied from, or that wrote it; null for a write-off made on the loan.</summary>
    public Guid? SourceEntryId { get; private set; }

    public static Result<LoanWriteOff> Create(
        Guid loanId, decimal amount, DateOnly date, string reason, LoanWriteOffFile? file, Guid writtenOffBy, DateTime nowUtc, Guid? sourceEntryId = null)
    {
        if (DomainErrors.Blank(reason))
        {
            return DomainErrors.ValueRequired;
        }

        if (amount <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new LoanWriteOff
        {
            Id = Guid.CreateVersion7(),
            LoanId = loanId,
            Amount = amount,
            Date = date,
            Reason = reason,
            AttachmentPath = file?.Path,
            AttachmentFileName = file?.FileName,
            AttachmentContentType = file?.ContentType,
            WrittenOffBy = writtenOffBy,
            WrittenOffAtUtc = nowUtc,
            SourceEntryId = sourceEntryId,
        };
    }
}

/// <summary>A stored file of a write-off.</summary>
internal sealed record LoanWriteOffFile(string Path, string FileName, string ContentType);

/// <summary>A write-off taken back, with its reason: the loan owes the amount again from <see cref="Date"/>. Insert-only,
/// and at most one for each write-off (unique index).</summary>
internal sealed class LoanWriteOffReversal
{
    private LoanWriteOffReversal()
    {
    }

    public Guid Id { get; private set; }
    public Guid WriteOffId { get; private set; }
    public DateOnly Date { get; private set; }
    public string Reason { get; private set; } = null!;
    public Guid ReversedBy { get; private set; }
    public DateTime ReversedAtUtc { get; private set; }

    public static Result<LoanWriteOffReversal> Create(Guid writeOffId, DateOnly date, string reason, Guid reversedBy, DateTime nowUtc)
    {
        if (DomainErrors.Blank(reason))
        {
            return DomainErrors.ValueRequired;
        }

        return new LoanWriteOffReversal
        {
            Id = Guid.CreateVersion7(),
            WriteOffId = writeOffId,
            Date = date,
            Reason = reason,
            ReversedBy = reversedBy,
            ReversedAtUtc = nowUtc,
        };
    }
}
