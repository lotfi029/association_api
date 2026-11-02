using Beneficiaries.Domain.Errors;
using SharedKernel;

namespace Beneficiaries.Domain.CaseData;

/// <summary>FC A2 (schema v5 §3): one income or expense line of a family - optionally one person's, optionally tied to a
/// need line (which then sets the person). The list is replaced as a whole (<c>PUT …/incomes</c>, plan §4); the old rows
/// are deleted - a recorded BR-007 exception (case-study lines, not a business fact; the audit log keeps them).</summary>
internal abstract class FamilyMoneyLine : Entity, IAuditable
{
    public const int NoteMax = 300;

    protected FamilyMoneyLine()
    {
    }

    public Guid FamilyId { get; protected set; }
    public Guid? BeneficiaryId { get; protected set; }
    public Guid? NeedLineId { get; protected set; }
    public decimal Amount { get; protected set; }
    public string? Note { get; protected set; }

    /// <summary>A3 (lifecycle): a person's line follows them to another family (a tracked update - audited).</summary>
    /// <remarks>FC-FIX-1 (M4): a link to a need line that stays behind (a closed need is history on the old family) is
    /// cleared, so the line never points into another family.</remarks>
    public void MoveToFamily(Guid familyId, bool needLineMoves)
    {
        FamilyId = familyId;
        if (!needLineMoves)
        {
            NeedLineId = null;
        }
    }

    protected Result Set(Guid familyId, Guid? beneficiaryId, Guid? needLineId, decimal amount, string? note)
    {
        if (amount < 0)
        {
            return DomainErrors.AmountNegative;
        }

        FamilyId = familyId;
        BeneficiaryId = beneficiaryId;
        NeedLineId = needLineId;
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

    public static Result<FamilyIncome> Create(Guid familyId, Guid? beneficiaryId, Guid incomeTypeId, Guid? needLineId, decimal amount, string? note)
    {
        var line = new FamilyIncome { IncomeTypeId = incomeTypeId };
        Result set = line.Set(familyId, beneficiaryId, needLineId, amount, note);
        return set.IsFailure ? set.Error : line;
    }
}

internal sealed class FamilyExpense : FamilyMoneyLine
{
    private FamilyExpense()
    {
    }

    public Guid ExpenseTypeId { get; private set; }

    public static Result<FamilyExpense> Create(Guid familyId, Guid? beneficiaryId, Guid expenseTypeId, Guid? needLineId, decimal amount, string? note)
    {
        var line = new FamilyExpense { ExpenseTypeId = expenseTypeId };
        Result set = line.Set(familyId, beneficiaryId, needLineId, amount, note);
        return set.IsFailure ? set.Error : line;
    }
}
