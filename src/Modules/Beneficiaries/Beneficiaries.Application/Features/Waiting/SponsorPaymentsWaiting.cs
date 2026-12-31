using Beneficiaries.Application.Features.Spn;
using Beneficiaries.Contracts;
using Beneficiaries.Domain.Sponsorships;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using Finance.Contracts.Parties;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Days;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;
using Suppliers.Contracts;

namespace Beneficiaries.Application.Features.Waiting;

/// <summary>Kind 1: the sponsors who pay soon or are late, by the sponsorships dashboard's own dues, payments and grace days
/// (<see cref="SpnDues"/>, <see cref="SpnCover"/>). The record is the sponsor, with the oldest day not paid in full in any sponsorship; while
/// that day is in its grace days the first text stands. A suspended sponsorship owes nothing, so it is not asked about, though the
/// dashboard still shows what it owed before.</summary>
internal sealed class SponsorPaymentsWaiting(
    BeneficiariesDbContext db, ISponsorshipMoneyReader sponsorshipMoney, ISupplierDirectory suppliers, INotificationDays notificationDays, TimeProvider timeProvider)
    : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [SponsorshipKinds.SponsorPayment];

    public bool IsMorning => true;

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        int days = await notificationDays.GetAsync(SponsorshipKinds.SponsorPayment, ct);
        int graceDays = (await SpnRules.SettingsAsync(db, ct)).GraceDays;
        Guid[] active = await db.Sponsorships.Where(s => s.Status == SponsorshipStatus.Active).Select(s => s.Id).ToArrayAsync(ct);
        List<SponsorshipMember> members = await db.SponsorshipMembers.AsNoTracking().Where(m => active.Contains(m.SponsorshipId)).ToListAsync(ct);
        List<SpnDue> dues = await SpnDues.LoadAsync(db, active, today.AddDays(days), ct);
        List<SpnMemberMoney> money = await SpnMoneyReads.MembersAsync(db, sponsorshipMoney, suppliers, members, dues, today, graceDays, ct);
        ILookup<Guid?, SpnDue> duesOf = dues.ToLookup(d => d.MemberId);

        return
        [
            .. from m in money
               let cover = SpnCover.Apply([.. duesOf[m.MemberId]], m.Paid, today, graceDays)
               where cover.FirstUnpaid is not null
               group (Day: cover.FirstUnpaid!.Value, IsLate: cover.LateCount > 0) by (m.SupplierId, m.SupplierNameAr) into sponsor
               let isLate = sponsor.Any(x => x.IsLate)
               select new WaitingRecord(
                   SponsorshipKinds.SponsorPayment, sponsor.Key.SupplierId, sponsor.Key.SupplierNameAr ?? "—", [BeneficiariesPermissions.SponsorPayments.Record],
                   sponsor.Min(x => x.Day), isLate ? WaitingStage.Late : WaitingStage.Before, isLate ? null : days),
        ];
    }
}
