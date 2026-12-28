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

/// <summary>The accounts the execute and confirm windows offer, for a caller who may post.</summary>
internal static class SpnPostAccounts
{
    public static async Task<IReadOnlyList<SpnPostAccount>> ForAsync(
        ISponsorshipPosting posting, ICurrentUser currentUser, CancellationToken ct)
    {
        if (!currentUser.HasPermission(FinancePermissions.Transactions.Submit))
        {
            return [];
        }

        IReadOnlyList<SponsorshipPostAccount> accounts = await posting.GetAccountsAsync(ct);
        return [.. accounts.Select(a => new SpnPostAccount(a.Id, a.Number, a.NameAr, a.Balance, a.Available))];
    }
}

internal sealed class GetSpnOrderExecuteCheckHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, ISponsorshipPosting posting)
    : IQueryHandler<GetSpnOrderExecuteCheckQuery, SpnExecuteCheck>
{
    public async Task<Result<SpnExecuteCheck>> HandleAsync(GetSpnOrderExecuteCheckQuery query, CancellationToken ct)
    {
        DisbursementOrder? order = await db.DisbursementOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == query.Id, ct);
        if (order is null)
        {
            return SponsorErrors.OrderNotFound;
        }

        // Goods: Inventory's issue, no money document.
        return order.Kind == OrderKind.Cash
            ? new SpnExecuteCheck(
                order.Total, currentUser.HasPermission(FinancePermissions.Transactions.Submit), await SpnPostAccounts.ForAsync(posting, currentUser, ct))
            : new SpnExecuteCheck(order.Total, false, []);
    }
}

internal sealed class GetSpnPaymentPostOptionsHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, ISponsorshipPosting posting)
    : IQueryHandler<GetSpnPaymentPostOptionsQuery, SpnPostOptions>
{
    public async Task<Result<SpnPostOptions>> HandleAsync(GetSpnPaymentPostOptionsQuery query, CancellationToken ct)
    {
        if (!await db.SponsorPayments.AsNoTracking().AnyAsync(p => p.Id == query.Id, ct))
        {
            return SponsorErrors.PaymentNotFound;
        }

        IReadOnlyList<SpnPostAccount> accounts = await SpnPostAccounts.ForAsync(posting, currentUser, ct);
        return new SpnPostOptions(currentUser.HasPermission(FinancePermissions.Transactions.Submit), accounts);
    }
}
