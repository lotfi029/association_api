using Beneficiaries.Contracts;
using BuildingBlocks;
using Inventory.Contracts;
using Inventory.Domain.Lending;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Inventory.Application.Features.Waiting;

/// <summary>Kinds 13 and 14: the loans of «المطلوب الآن» in lending, by the page's own read (<see cref="LendingDue"/>) and its two settings.
/// A loan is called by its family only: what was lent, and why, may tell of an illness.</summary>
internal sealed class LendingWaiting(InventoryDbContext db, IWarehouseContext warehouses, IFamilyDirectory families, TimeProvider timeProvider) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [InventoryKinds.LoanReturn, InventoryKinds.OpenLoanFollowUp];

    public bool IsMorning => true;

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        LendingDueSettings due = await LendingDue.SettingsAsync(db, ct);
        var loans = await LendingDue.WhereNow(db.Lendings.ApplyWarehouseScope(warehouses), today, due)
            .Select(l => new { l.Id, l.FamilyId, l.Status, l.PeriodType, l.LentOn, l.ExpectedReturnDate })
            .ToListAsync(ct);
        Guid[] households = [.. loans.Select(l => l.FamilyId).Distinct()];
        var names = (households.Length == 0 ? [] : await families.GetAsync(households, ct)).ToDictionary(f => f.Id, f => f.FullNameAr);

        return
        [
            .. from l in loans
               let name = names.GetValueOrDefault(l.FamilyId, "—")
               select l.PeriodType == LendingPeriodType.Open
                   ? new WaitingRecord(InventoryKinds.OpenLoanFollowUp, l.Id, name, [InventoryPermissions.Lending.Manage], l.LentOn)
                   : LendingDue.IsOverdue(l.Status, l.PeriodType, l.ExpectedReturnDate, today)
                       ? new WaitingRecord(InventoryKinds.LoanReturn, l.Id, name, [InventoryPermissions.Lending.Manage], l.ExpectedReturnDate, WaitingStage.Late)
                       : new WaitingRecord(
                           InventoryKinds.LoanReturn, l.Id, name, [InventoryPermissions.Lending.Manage], l.ExpectedReturnDate, WaitingStage.Before, due.DueSoonDays),
        ];
    }
}
