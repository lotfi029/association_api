using Beneficiaries.Application.Features.Spn;
using Beneficiaries.Contracts;
using Beneficiaries.Domain.Sponsorships;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Days;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;
using Suppliers.Contracts;

namespace Beneficiaries.Application.Features.Waiting;

/// <summary>Kinds 3 to 6: a sponsorship that ends soon, and the work of the sponsorships dashboard (<see cref="SpnWork"/>) that nobody has
/// done for some days. A record is called by its number or by who it is for, never by an amount or a need's title: a title may tell of
/// an illness.</summary>
internal sealed class SponsorshipWorkWaiting(
    BeneficiariesDbContext db, ISupplierDirectory suppliers, INotificationDays notificationDays, TimeProvider timeProvider) : IWaitingSource
{
    public IReadOnlyList<int> Kinds =>
    [
        SponsorshipKinds.SponsorshipEnding, SponsorshipKinds.PaymentToConfirm, SponsorshipKinds.UnfinishedPayoutOrder, SponsorshipKinds.NeedWithoutSponsorship,
    ];

    public bool IsMorning => true;

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        return [.. await EndingAsync(today, ct), .. await PaymentsAsync(today, ct), .. await OrdersAsync(today, ct), .. await NeedsAsync(today, ct)];
    }

    /// <summary>One whose end has passed waits until it is closed or its end is changed; the text of its last day stands.</summary>
    private async Task<IEnumerable<WaitingRecord>> EndingAsync(DateOnly today, CancellationToken ct)
    {
        int days = await notificationDays.GetAsync(SponsorshipKinds.SponsorshipEnding, ct);
        DateOnly soon = today.AddDays(days);
        var ending = await db.Sponsorships
            .Where(s => (s.Status == SponsorshipStatus.Active || s.Status == SponsorshipStatus.Suspended) && s.EndDate <= soon)
            .Select(s => new { s.Id, s.Number, s.EndDate }).ToListAsync(ct);
        return ending.Select(s => new WaitingRecord(
            SponsorshipKinds.SponsorshipEnding, s.Id, s.Number, [BeneficiariesPermissions.Sponsorships.Manage], s.EndDate,
            s.EndDate > today ? WaitingStage.Before : WaitingStage.OnTheDay));
    }

    private async Task<IEnumerable<WaitingRecord>> PaymentsAsync(DateOnly today, CancellationToken ct)
    {
        DateTime before = await WaitedSinceAsync(SponsorshipKinds.PaymentToConfirm, today, ct);
        var payments = await SpnWork.UnconfirmedPayments(db).Where(p => p.CreatedAtUtc < before).Select(p => new { p.Id, p.SupplierId }).ToListAsync(ct);
        SpnRecipientNames names = await SpnRecipientNames.LoadAsync(db, suppliers, payments.Select(p => ((Guid?)null, (Guid?)p.SupplierId)), ct);
        return payments.Select(p => new WaitingRecord(
            SponsorshipKinds.PaymentToConfirm, p.Id, names.SponsorName(p.SupplierId), [BeneficiariesPermissions.SponsorPayments.Record]));
    }

    private async Task<IEnumerable<WaitingRecord>> OrdersAsync(DateOnly today, CancellationToken ct)
    {
        DateTime before = await WaitedSinceAsync(SponsorshipKinds.UnfinishedPayoutOrder, today, ct);
        var orders = await SpnWork.UnfinishedOrders(db).Where(o => o.CreatedAtUtc < before).Select(o => new { o.Id, o.Number }).ToListAsync(ct);
        return orders.Select(o => new WaitingRecord(
            SponsorshipKinds.UnfinishedPayoutOrder, o.Id, o.Number, [BeneficiariesPermissions.SponsorOrders.Prepare]));
    }

    /// <summary>A need waits for a sponsorship since it was approved, or since its last one ended.</summary>
    private async Task<IEnumerable<WaitingRecord>> NeedsAsync(DateOnly today, CancellationToken ct)
    {
        int days = await notificationDays.GetAsync(SponsorshipKinds.NeedWithoutSponsorship, ct);
        DateTime before = await WaitedSinceAsync(SponsorshipKinds.NeedWithoutSponsorship, today, ct);
        DateOnly lastDay = today.AddDays(-days);
        var needs = await SpnWork.NeedsWithoutSponsorship(db)
            .Where(n => (n.ApprovedAtUtc ?? n.CreatedAtUtc) < before && !db.NeedAssignments.Any(a => a.NeedId == n.Id && a.ToDate > lastDay))
            .Select(n => new { n.Id, n.FamilyId, n.RecipientSupplierId }).ToListAsync(ct);
        SpnRecipientNames names = await SpnRecipientNames.LoadAsync(db, suppliers, needs.Select(n => (n.FamilyId, n.RecipientSupplierId)), ct);
        return needs.Select(n => new WaitingRecord(
            SponsorshipKinds.NeedWithoutSponsorship, n.Id, names.Label(n.FamilyId, n.RecipientSupplierId), [BeneficiariesPermissions.Sponsorships.Manage]));
    }

    /// <summary>What was made before this instant has waited the kind's number of days, by the calendar of the organization.</summary>
    private async Task<DateTime> WaitedSinceAsync(int kind, DateOnly today, CancellationToken ct) =>
        OrganizationCalendar.LocalDayStartUtc(today.AddDays(1 - await notificationDays.GetAsync(kind, ct)));
}
