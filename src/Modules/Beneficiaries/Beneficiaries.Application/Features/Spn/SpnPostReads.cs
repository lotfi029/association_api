using Beneficiaries.Contracts;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Sponsorships;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts;
using Finance.Contracts.Parties;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features.Spn;

/// <summary>PTY phase 3 - the reads behind the execute and confirm windows. No lock (a read has no transaction, so
/// <see cref="SpnCharges"/> takes none); execute re-plans under its locks, so these figures are a preview only.</summary>
internal static class SpnPostAccounts
{
    public static async Task<IReadOnlyList<SpnPostAccount>> ForAsync(
        ISponsorshipPosting posting, ICurrentUser currentUser, Guid fundId, CancellationToken ct)
    {
        if (!currentUser.HasPermission(FinancePermissions.Transactions.Submit))
        {
            return [];
        }

        IReadOnlyList<SponsorshipPostAccount> accounts = await posting.GetAccountsAsync(fundId, ct);
        return [.. accounts.Select(a => new SpnPostAccount(a.Id, a.Number, a.NameAr, a.Balance, a.Available))];
    }
}

internal sealed class GetSpnOrderExecuteCheckHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, IPartyBalanceReader partyBalances, ISponsorshipPosting posting)
    : IQueryHandler<GetSpnOrderExecuteCheckQuery, SpnExecuteCheck>
{
    public async Task<Result<SpnExecuteCheck>> HandleAsync(GetSpnOrderExecuteCheckQuery query, CancellationToken ct)
    {
        DisbursementOrder? order = await db.DisbursementOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == query.Id, ct);
        if (order is null)
        {
            return SponsorErrors.OrderNotFound;
        }

        bool canCharge = currentUser.HasPermission(BeneficiariesPermissions.SponsorOrders.ChargeAssociation);
        bool canPost = currentUser.HasPermission(FinancePermissions.Transactions.Submit);
        if (order.Kind != OrderKind.Cash)
        {
            return new SpnExecuteCheck(order.Total, 0, 0, 0, canCharge, false, []);
        }

        List<OrderLine> live = await db.OrderLines.AsNoTracking().Where(l => l.OrderId == order.Id && l.IsLiveLine).ToListAsync(ct);
        SpnChargePlan plan = await SpnCharges.PlanAsync(db, partyBalances, order, live, ct, withAssociation: true);
        IReadOnlyList<SpnPostAccount> accounts = await SpnPostAccounts.ForAsync(posting, currentUser, order.FundId, ct);
        return new SpnExecuteCheck(order.Total, plan.Available, plan.Shortfall, plan.AssociationAvailable, canCharge, canPost, accounts);
    }
}

internal sealed class GetSpnPaymentPostOptionsHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, ISponsorshipPosting posting)
    : IQueryHandler<GetSpnPaymentPostOptionsQuery, SpnPostOptions>
{
    public async Task<Result<SpnPostOptions>> HandleAsync(GetSpnPaymentPostOptionsQuery query, CancellationToken ct)
    {
        Guid? fundId = await db.SponsorPayments.AsNoTracking().Where(p => p.Id == query.Id)
            .Select(p => (Guid?)p.FundId).FirstOrDefaultAsync(ct);
        if (fundId is null)
        {
            return SponsorErrors.PaymentNotFound;
        }

        IReadOnlyList<SpnPostAccount> accounts = await SpnPostAccounts.ForAsync(posting, currentUser, fundId.Value, ct);
        return new SpnPostOptions(currentUser.HasPermission(FinancePermissions.Transactions.Submit), accounts);
    }
}
