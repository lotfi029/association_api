using Beneficiaries.Domain.Errors;
using SharedKernel;

namespace Beneficiaries.Domain.CaseData;

/// <summary>FC A2 (schema v5 §3): one income or expense line of a family, optionally one person's. NWF (D26): a money line has
/// no link to a need; a need made from an expense line points back at it (<c>Need.SourceExpenseLineId</c>). The list is saved
/// as a whole (<c>PUT …/incomes|expenses</c>): a kept line is updated in place, a missing one is deleted - a recorded BR-007
/// exception (case-study lines, not a business fact; the audit log keeps them).</summary>
internal abstract class FamilyMoneyLine : Entity, IAuditable
{
    public const int NoteMax = 300;

    protected FamilyMoneyLine()
    {
    }

    public Guid FamilyId { get; protected set; }
    public Guid? BeneficiaryId { get; protected set; }
    public decimal Amount { get; protected set; }
    public string? Note { get; protected set; }

    /// <summary>A3 (lifecycle): a person's line follows them to another family (a tracked update - audited).</summary>
    public void MoveToFamily(Guid familyId) => FamilyId = familyId;

    protected Result Set(Guid familyId, Guid? beneficiaryId, decimal amount, string? note)
    {
        if (amount < 0)
        {
            return DomainErrors.AmountNegative;
        }

        FamilyId = familyId;
        BeneficiaryId = beneficiaryId;
        Amount = amount;
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        return Result.Success();
    }
}

internal sealed class FamilyIncome : FamilyMoneyLine
{
    private FamilyIncome()
    {
    }

    public Guid IncomeTypeId { get; private set; }

    public static Result<FamilyIncome> Create(Guid familyId, Guid? beneficiaryId, Guid incomeTypeId, decimal amount, string? note)
    {
        var line = new FamilyIncome { IncomeTypeId = incomeTypeId };
        Result set = line.Set(familyId, beneficiaryId, amount, note);
        return set.IsFailure ? set.Error : line;
    }

    /// <summary>NWF: the list save keeps a sent line's id (the line is edited in place, not replaced).</summary>
    public Result Update(Guid? beneficiaryId, Guid incomeTypeId, decimal amount, string? note)
    {
        Result set = Set(FamilyId, beneficiaryId, amount, note);
        if (set.IsSuccess)
        {
            IncomeTypeId = incomeTypeId;
        }

        return set;
    }
}

/// <summary>D28: an expense line is «قائم» (Open) or «مكتمل» (Completed).</summary>
internal enum FamilyExpenseStatus
{
    Open = 1,
    Completed = 2,
}

internal sealed class FamilyExpense : FamilyMoneyLine
{
    private FamilyExpense()
    {
    }

    public Guid ExpenseTypeId { get; private set; }

    /// <summary>D28: a Completed line leaves the family's expense total and can't be converted to a need.</summary>
    public FamilyExpenseStatus Status { get; private set; } = FamilyExpenseStatus.Open;

    /// <summary>The Cairo date the line was completed; null while Open.</summary>
    public DateOnly? StatusDate { get; private set; }

    public static Result<FamilyExpense> Create(Guid familyId, Guid? beneficiaryId, Guid expenseTypeId, decimal amount, string? note)
    {
        var line = new FamilyExpense { ExpenseTypeId = expenseTypeId };
        Result set = line.Set(familyId, beneficiaryId, amount, note);
        return set.IsFailure ? set.Error : line;
    }

    /// <summary>NWF (03): the list save keeps a kept line's id and its status - status is not part of the body.</summary>
    public Result Update(Guid? beneficiaryId, Guid expenseTypeId, decimal amount, string? note)
    {
        Result set = Set(FamilyId, beneficiaryId, amount, note);
        if (set.IsSuccess)
        {
            ExpenseTypeId = expenseTypeId;
        }

        return set;
    }

    /// <summary>D28: «تعليم كمكتمل», «يُعلَّم مكتملًا الآن» or the need it became completed.</summary>
    public Result Complete(DateOnly date)
    {
        if (Status != FamilyExpenseStatus.Open)
        {
            return CaseDataErrors.ExpenseLineNotOpen;
        }

        Status = FamilyExpenseStatus.Completed;
        StatusDate = date;
        return Result.Success();
    }

    /// <summary>D28: «إعادة فتح» - the line counts in the total again and may be converted again.</summary>
    public Result Reopen()
    {
        if (Status != FamilyExpenseStatus.Completed)
        {
            return CaseDataErrors.ExpenseLineNotCompleted;
        }

        Status = FamilyExpenseStatus.Open;
        StatusDate = null;
        return Result.Success();
    }
}
