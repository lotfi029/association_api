using Inventory.Infrastructure;
using Inventory.Infrastructure.Lendings;
using Notifications.Contracts.Days;
using Notifications.Contracts.Kinds;

namespace Inventory.Application.Features.Waiting;

/// <summary>The numbers of kinds 13 and 14: the two lending settings (<see cref="LendingDue"/>).</summary>
internal sealed class LendingNumbers(InventoryDbContext db) : IKindNumbers
{
    public async Task<IReadOnlyDictionary<int, int>> GetAsync(CancellationToken ct = default)
    {
        LendingDueSettings due = await LendingDue.SettingsAsync(db, ct);
        return new Dictionary<int, int> { [InventoryKinds.LoanReturn] = due.DueSoonDays, [InventoryKinds.OpenLoanFollowUp] = due.OpenFollowUpDays };
    }
}
