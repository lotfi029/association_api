using Beneficiaries.Contracts;
using Beneficiaries.Domain.CaseData;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using ExpenseLine = Beneficiaries.Domain.CaseData.FamilyExpense;
using IncomeLine = Beneficiaries.Domain.CaseData.FamilyIncome;

namespace Beneficiaries.Application.Features.FamilyMoney;

internal sealed class ReplaceFamilyMoneyValidator : AbstractValidator<ReplaceFamilyMoneyCommand>
{
    public const int MaxLines = 100;

    public ReplaceFamilyMoneyValidator()
    {
        RuleFor(c => c.Lines).NotNull().Must(l => l is null || l.Count <= MaxLines).WithMessage("حتى 100 بند.");
        RuleFor(c => c.Lines).Must(l => l is null || l.Where(x => x.Id is not null).GroupBy(x => x.Id).All(g => g.Count() == 1))
            .WithMessage("البند مكرر في القائمة.");
        RuleForEach(c => c.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.TypeId).NotEmpty().WithMessage("اختر النوع.");
            l.RuleFor(x => x.Amount).GreaterThanOrEqualTo(0).WithMessage("المبلغ لا يكون سالبًا.")
                .LessThanOrEqualTo(10_000_000).PrecisionScale(12, 2, true).WithMessage("المبلغ: رقم بخانتين عشريتين على الأكثر.");
            l.RuleFor(x => x.Note).MaximumLength(FamilyMoneyLine.NoteMax).WithMessage("الملاحظة طويلة.");
        });
    }
}

/// <summary>Inventory.Beneficiaries.Update. <c>PUT /api/families/{id}/incomes|expenses</c> saves the family's list (plan §4),
/// then recomputes the totals (F8). NWF (03): a sent line with an id edits that stored line in place, so it keeps its id and
/// an expense line keeps its status (D28; status is not in the body); a line without an id is new; a stored line not sent is
/// deleted (a recorded BR-007 exception; the audit log keeps it). Every sent id must be a line of THIS family and THIS list,
/// else 404. A person must be in the family. Income: one line per (person, type); expenses: no uniqueness (D29). Without
/// Members.Health a line that was tied to a medical need before NWF is kept exactly as stored and a sent copy is ignored.</summary>
internal sealed class ReplaceFamilyMoneyHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : ICommandHandler<ReplaceFamilyMoneyCommand, FamilyTotals>
{
    public async Task<Result<FamilyTotals>> HandleAsync(ReplaceFamilyMoneyCommand command, CancellationToken ct = default)
    {
        if (!MoneyKinds.TryParse(command.Kind, out bool incomes))
        {
            return Result.Failure<FamilyTotals>(CaseDataErrors.MoneyKindUnknown);
        }

        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(command.FamilyId)], ct);
        if (!await db.Families.AnyAsync(f => f.Id == command.FamilyId, ct))
        {
            return Result.Failure<FamilyTotals>(FamilyErrors.NotFound);
        }

        MoneyListPlan? plan = await PlanAsync(command, incomes, ct);
        if (plan is null)
        {
            return Result.Failure<FamilyTotals>(CaseDataErrors.MoneyLineNotFound);
        }

        Result checks = await CheckAsync(command, plan, incomes, ct);
        if (checks.IsFailure)
        {
            return checks.Error;
        }

        Result applied = Apply(command, plan, incomes);
        if (applied.IsFailure)
        {
            return applied.Error;
        }

        await db.SaveChangesAsync(ct);
        // FC-FIX-2 (R-H3, D4): removing the last income line sets the monthly income to the (now zero) lines' total.
        bool incomeLinesRemoved = incomes && plan.Stored.Count > 0 && command.Lines.Count == 0 && plan.Kept.Count == 0;
        FamilyTotals? totals = await FamilyTotalsService.RecomputeAsync(db, command.FamilyId, ct, incomeLinesRemoved);
        return FamilyTotalsService.ForCaller(totals!, currentUser);
    }

    /// <summary>The stored lines, the ones kept as stored (legacy-medical, no Health) and the sent ones to write. Null when a
    /// sent id is not a line of this family's list.</summary>
    private async Task<MoneyListPlan?> PlanAsync(ReplaceFamilyMoneyCommand command, bool incomes, CancellationToken ct)
    {
        Dictionary<Guid, FamilyMoneyLine> stored = incomes
            ? await db.FamilyIncomes.Where(l => l.FamilyId == command.FamilyId).ToDictionaryAsync(l => l.Id, l => (FamilyMoneyLine)l, ct)
            : await db.FamilyExpenses.Where(l => l.FamilyId == command.FamilyId).ToDictionaryAsync(l => l.Id, l => (FamilyMoneyLine)l, ct);
        if (command.Lines.Any(l => l.Id is Guid id && !stored.ContainsKey(id)))
        {
            return null;
        }

        Guid[] storedIds = [.. stored.Keys];
        HashSet<Guid> kept = currentUser.HasHealth()
            ? []
            : [.. await SensitiveNeeds.LegacyIds(db).Where(id => storedIds.Contains(id)).ToListAsync(ct)];
        List<MoneyLineInput> sent = [.. command.Lines.Where(l => l.Id is not Guid id || !kept.Contains(id))];
        return new MoneyListPlan(stored, kept, sent);
    }

    private async Task<Result> CheckAsync(ReplaceFamilyMoneyCommand command, MoneyListPlan plan, bool incomes, CancellationToken ct)
    {
        Guid[] typeIds = [.. plan.Sent.Select(l => l.TypeId).Distinct()];
        var types = incomes
            ? await db.IncomeTypes.AsNoTracking().Where(t => typeIds.Contains(t.Id)).Select(t => new { t.Id, t.IsActive }).ToListAsync(ct)
            : await db.ExpenseTypes.AsNoTracking().Where(t => typeIds.Contains(t.Id)).Select(t => new { t.Id, t.IsActive }).ToListAsync(ct);
        if (types.Count != typeIds.Length)
        {
            return CaseDataErrors.MoneyTypeNotFound;
        }

        HashSet<Guid> storedTypes = [.. plan.Stored.Values.Select(TypeOf)];
        if (types.Any(t => !t.IsActive && !storedTypes.Contains(t.Id)))
        {
            return CaseDataErrors.MoneyTypeInactive;
        }

        HashSet<Guid> familyPeople = [.. await db.Beneficiaries.AsNoTracking().Where(b => b.FamilyId == command.FamilyId).Select(b => b.Id).ToListAsync(ct)];
        if (plan.Sent.Any(l => l.BeneficiaryId is Guid p && !familyPeople.Contains(p)))
        {
            return CaseDataErrors.MoneyBeneficiaryNotInFamily;
        }

        return incomes && HasIncomeDuplicate(plan) ? CaseDataErrors.MoneyLineDuplicate : Result.Success();
    }

    /// <summary>D29 keeps the rule for income only: one line per (person, type), the kept lines included.</summary>
    private static bool HasIncomeDuplicate(MoneyListPlan plan)
    {
        var keys = new HashSet<(Guid?, Guid)>(plan.Kept.Select(id => (plan.Stored[id].BeneficiaryId, TypeOf(plan.Stored[id]))));
        return plan.Sent.Any(l => !keys.Add((l.BeneficiaryId, l.TypeId)));
    }

    private Result Apply(ReplaceFamilyMoneyCommand command, MoneyListPlan plan, bool incomes)
    {
        HashSet<Guid> written = [.. plan.Kept];
        foreach (MoneyLineInput line in plan.Sent)
        {
            Result saved = line.Id is Guid id ? Update(plan.Stored[id], line) : Add(command.FamilyId, line, incomes);
            if (saved.IsFailure)
            {
                return saved;
            }

            if (line.Id is Guid kept)
            {
                written.Add(kept);
            }
        }

        db.RemoveRange(plan.Stored.Values.Where(s => !written.Contains(s.Id)));
        return Result.Success();
    }

    private static Result Update(FamilyMoneyLine stored, MoneyLineInput line) => stored switch
    {
        IncomeLine income => income.Update(line.BeneficiaryId, line.TypeId, line.Amount, line.Note),
        ExpenseLine expense => expense.Update(line.BeneficiaryId, line.TypeId, line.Amount, line.Note),
        _ => CaseDataErrors.MoneyKindUnknown,
    };

    private Result Add(Guid familyId, MoneyLineInput line, bool incomes)
    {
        if (incomes)
        {
            Result<IncomeLine> income = IncomeLine.Create(familyId, line.BeneficiaryId, line.TypeId, line.Amount, line.Note);
            if (income.IsFailure)
            {
                return income.Error;
            }

            db.FamilyIncomes.Add(income.Value!);
            return Result.Success();
        }

        Result<ExpenseLine> expense = ExpenseLine.Create(familyId, line.BeneficiaryId, line.TypeId, line.Amount, line.Note);
        if (expense.IsFailure)
        {
            return expense.Error;
        }

        db.FamilyExpenses.Add(expense.Value!);
        return Result.Success();
    }

    private static Guid TypeOf(FamilyMoneyLine line) => line is IncomeLine i ? i.IncomeTypeId : ((ExpenseLine)line).ExpenseTypeId;

    private sealed record MoneyListPlan(Dictionary<Guid, FamilyMoneyLine> Stored, HashSet<Guid> Kept, List<MoneyLineInput> Sent);
}
