using Inventory.Contracts;
using Inventory.Domain.Lending;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Inventory.Application.Features.Waiting;

/// <summary>Kind 17: the requests of «تنتظر التكهين», called by their number: what is retired, and why, may tell of an illness.</summary>
internal sealed class RetirementWaiting(InventoryDbContext db, IWarehouseContext warehouses) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [InventoryKinds.RetirementToCarryOut];

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        var requests = await db.RetirementRequests.ApplyWarehouseScope(warehouses).Where(r => r.Status == RetirementStatus.Pending)
            .Select(r => new { r.Id, r.Number }).ToListAsync(ct);

        return [.. requests.Select(r => new WaitingRecord(InventoryKinds.RetirementToCarryOut, r.Id, r.Number, [InventoryPermissions.Retirement.Request]))];
    }
}
