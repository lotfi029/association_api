using Beneficiaries.Application.Features.Spn;
using Beneficiaries.Contracts;
using Beneficiaries.Domain.Sponsorships;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using Finance.Contracts.Parties;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Beneficiaries.Application.Features.Waiting;

/// <summary>Kind 2: the sponsorships with a payout due by today and on no order, by the read of «المستحقات القادمة»
/// (<see cref="SpnDisbursement"/>); a payout the pocket lacks the money for waits too, as its order can be made. The record is the
/// sponsorship, by its number: what is paid out, and for what, may tell of an illness.</summary>
internal sealed class PayoutsWaiting(BeneficiariesDbContext db, ISponsorshipMoneyReader sponsorshipMoney, TimeProvider timeProvider) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [SponsorshipKinds.PayoutDue];

    public bool IsMorning => true;

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        int graceDays = (await SpnRules.SettingsAsync(db, ct)).GraceDays;
        var active = await db.Sponsorships.Where(s => s.Status == SponsorshipStatus.Active).Select(s => new { s.Id, s.Number, s.FundId }).ToListAsync(ct);
        List<SpnDueFunded> due = await SpnDisbursement.LoadAsync(db, sponsorshipMoney, [.. active.Select(s => s.FundId)], today, today, graceDays, ct);
        ILookup<Guid, DateOnly> dueDays = due.ToLookup(r => r.Due.SponsorshipId, r => r.Due.Day);

        return
        [
            .. active.Where(s => dueDays.Contains(s.Id)).Select(s => new WaitingRecord(
                SponsorshipKinds.PayoutDue, s.Id, s.Number, [BeneficiariesPermissions.SponsorOrders.Prepare], dueDays[s.Id].Min())),
        ];
    }
}
