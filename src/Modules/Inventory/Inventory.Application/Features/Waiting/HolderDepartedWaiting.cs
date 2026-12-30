using Beneficiaries.Contracts;
using BuildingBlocks;
using Inventory.Contracts;
using Inventory.Domain.Lending;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Inventory.Application.Features.Waiting;

/// <summary>Kind 18: a person who held lent devices died, or left the family. The family's history names the person, so the loans are those
/// lent to that person that were with them at that moment, each told alone; one lent to the family as a whole is not among them. A loan is
/// called by its family only.</summary>
internal sealed class HolderDepartedWaiting(
    InventoryDbContext db, IWarehouseContext warehouses, IMemberDepartureReader departures, IFamilyDirectory families, TimeProvider timeProvider) : IWaitingSource
{
    // In the order of the kind's texts.
    private const int Died = 0;
    private const int Left = 1;

    /// <summary>As kind 16 (<see cref="PurchaseOrderReceivedWaiting"/>): then it is left out, so that its matter ends.</summary>
    private static readonly TimeSpan AnsweredFor = TimeSpan.FromDays(30);

    public IReadOnlyList<int> Kinds => [InventoryKinds.HolderDiedOrLeft];

    public bool StartsWithHistory => true;

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        IReadOnlyList<MemberDeparture> departed = await departures.GetWithLendingAsync((timeProvider.GetUtcNow() - AnsweredFor).UtcDateTime, ct);
        if (departed.Count == 0)
        {
            return [];
        }

        Guid[] people = [.. departed.Select(d => d.MemberId).Distinct()];
        var lent = await db.Lendings.ApplyWarehouseScope(warehouses)
            .Where(l => l.BeneficiaryId != null && people.Contains(l.BeneficiaryId.Value))
            .Join(db.LendingItems.Where(i => i.HandedOverAtUtc != null), l => l.Id, i => i.LendingId, (l, i) => new
            {
                l.Id,
                l.FamilyId,
                MemberId = l.BeneficiaryId!.Value,
                i.HandedOverAtUtc,
                i.ClosedAtUtc,
            })
            .ToListAsync(ct);
        // One who was recorded as gone and then as dead: the last one is told, on a day of its own.
        var told = departed
            .SelectMany(d => lent.Where(l => l.MemberId == d.MemberId && l.HandedOverAtUtc <= d.AtUtc && (l.ClosedAtUtc is null || l.ClosedAtUtc > d.AtUtc))
                .Select(l => new { l.Id, l.FamilyId, d.Died, d.AtUtc }))
            .GroupBy(l => l.Id).Select(loan => loan.MaxBy(l => l.AtUtc)!).ToList();
        var names = (await families.GetAsync([.. told.Select(l => l.FamilyId).Distinct()], ct)).ToDictionary(f => f.Id, f => f.FullNameAr);

        return
        [
            .. told.Select(l => new WaitingRecord(
                InventoryKinds.HolderDiedOrLeft, l.Id, names.GetValueOrDefault(l.FamilyId, "—"), [InventoryPermissions.Lending.Manage], OrganizationCalendar.ToLocalDate(l.AtUtc))
            {
                Text = l.Died ? Died : Left,
            }),
        ];
    }
}
