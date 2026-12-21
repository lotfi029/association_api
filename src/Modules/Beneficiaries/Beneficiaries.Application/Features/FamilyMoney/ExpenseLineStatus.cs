using Beneficiaries.Contracts;
using Beneficiaries.Domain.CaseData;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features.FamilyMoney;

/// <summary>Inventory.Beneficiaries.Update. <c>POST /api/families/{id}/expenses/{lineId}/complete</c> (D28 «تعليم كمكتمل»):
/// Open → Completed today; the line leaves the family's expense total.</summary>
internal sealed class CompleteExpenseLineHandler(BeneficiariesDbContext db, TimeProvider timeProvider, ICurrentUser currentUser)
    : ICommandHandler<CompleteExpenseLineCommand, FamilyTotals>
{
    public Task<Result<FamilyTotals>> HandleAsync(CompleteExpenseLineCommand command, CancellationToken ct = default) =>
        ExpenseLineChange.ApplyAsync(db, command.FamilyId, command.LineId, line => line.Complete(OrganizationCalendar.Today(timeProvider)), currentUser, ct);
}

/// <summary>Inventory.Beneficiaries.Update. <c>POST /api/families/{id}/expenses/{lineId}/reopen</c> (D28 «إعادة فتح»):
/// Completed → Open; the line counts again and may be converted again.</summary>
internal sealed class ReopenExpenseLineHandler(BeneficiariesDbContext db, ICurrentUser currentUser) : ICommandHandler<ReopenExpenseLineCommand, FamilyTotals>
{
    public Task<Result<FamilyTotals>> HandleAsync(ReopenExpenseLineCommand command, CancellationToken ct = default) =>
        ExpenseLineChange.ApplyAsync(db, command.FamilyId, command.LineId, line => line.Reopen(), currentUser, ct);
}

/// <summary>One status change on one expense line, under the family key (every expense-line writer takes it), then the
/// totals.</summary>
internal static class ExpenseLineChange
{
    public static async Task<Result<FamilyTotals>> ApplyAsync(
        BeneficiariesDbContext db, Guid familyId, Guid lineId, Func<FamilyExpense, Result> change, ICurrentUser currentUser,
        CancellationToken ct)
    {
        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(familyId)], ct);
        FamilyExpense? line = await db.FamilyExpenses.FirstOrDefaultAsync(l => l.Id == lineId && l.FamilyId == familyId, ct);
        if (line is null)
        {
            return CaseDataErrors.MoneyLineNotFound;
        }

        Result changed = change(line);
        if (changed.IsFailure)
        {
            return changed.Error;
        }

        FamilyTotals? totals = await FamilyTotalsService.RecomputeAsync(db, familyId, ct);
        return FamilyTotalsService.ForCaller(totals!, currentUser);
    }
}
