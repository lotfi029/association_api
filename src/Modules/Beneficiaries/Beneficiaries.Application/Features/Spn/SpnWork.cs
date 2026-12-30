using Beneficiaries.Domain.Sponsorships;
using Beneficiaries.Infrastructure;

namespace Beneficiaries.Application.Features.Spn;

/// <summary>What of the sponsorships is not finished: the counts of the dashboard, and what their notifications are made of
/// (association_docs#299). One rule for both.</summary>
internal static class SpnWork
{
    public static IQueryable<SponsorNeed> NeedsWithoutSponsorship(BeneficiariesDbContext db) =>
        db.SponsorNeeds.Where(n => n.Status == SponsorNeedStatus.Approved && !db.NeedAssignments.Any(a => a.NeedId == n.Id && a.Status == AssignmentStatus.Active));

    public static IQueryable<SponsorPayment> UnconfirmedPayments(BeneficiariesDbContext db) => db.SponsorPayments.Where(p => p.Status == SponsorPaymentStatus.Pending);

    public static IQueryable<DisbursementOrder> UnfinishedOrders(BeneficiariesDbContext db) =>
        db.DisbursementOrders.Where(o => o.Status == OrderStatus.Prepared || o.Status == OrderStatus.Approved || o.Status == OrderStatus.Executed);
}
