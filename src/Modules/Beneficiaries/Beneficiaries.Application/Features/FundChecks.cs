using Beneficiaries.Application.Features.Needs;
using Beneficiaries.Contracts;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Domain.Sponsorships;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts.Funds;
using Finance.Contracts.Parties;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

/// <summary>association_docs#138: the fund checks of this module's windows. The amount is always the saved record's.</summary>
internal static class RecordFundChecks
{
    /// <summary>The record itself is the source: a document already made from it and still waiting isn't counted twice.</summary>
    public static async Task<Result<RecordFundCheck?>> ReadAsync(
        IFundCheckReader funds, Guid fundId, Guid recordId, decimal amount, bool showAmount, CancellationToken ct)
    {
        FundCheck? fund = (await funds.CheckAsync([new FundCheckRequest(fundId, amount, recordId)], ct)).FirstOrDefault();
        return fund is null ? None : new RecordFundCheck(
            fund.FundId, fund.FundNameAr, fund.IsActive, showAmount ? amount : null, fund.Balance, fund.Waiting, fund.Missing, fund.Enough);
    }

    public static Result<RecordFundCheck?> None => Result.Success<RecordFundCheck?>(null);
}

/// <summary>A money need, read as <c>GET /api/needs/{id}</c> reads it: 404 for a sensitive one without Members.Health and for a
/// stock need when the caller only reads money needs. A stock need sends no money: nothing to check.</summary>
internal sealed class GetNeedFundCheckHandler(BeneficiariesDbContext db, ICurrentUser currentUser, IAccountDirectory accounts, IFundCheckReader funds)
    : IQueryHandler<GetNeedFundCheckQuery, RecordFundCheck?>
{
    public async Task<Result<RecordFundCheck?>> HandleAsync(GetNeedFundCheckQuery query, CancellationToken ct = default)
    {
        Need? need = await NeedView.Visible(db, NeedView.Readable(db.Needs.Where(n => n.Id == query.NeedId), currentUser), currentUser.HasHealth())
            .AsNoTracking().FirstOrDefaultAsync(ct);
        if (need is null)
        {
            return CaseDataErrors.NeedNotFound;
        }

        if (need.Kind != NeedKind.Finance || !need.IsDraft || need.Amount is not (> 0 and decimal amount)
            || await FundAsync(need.AccountId, ct) is not Guid fundId)
        {
            return RecordFundChecks.None;
        }

        return await RecordFundChecks.ReadAsync(funds, fundId, need.Id, amount, NeedView.CanSeeMoney(currentUser), ct);
    }

    /// <summary>The press pays from the account's fund of today, never the fund stored on the need; a need without an account gets
    /// the default account for needs.</summary>
    private async Task<Guid?> FundAsync(Guid? accountId, CancellationToken ct) =>
        accountId is Guid id ? await accounts.GetFundIdAsync(id, ct) : (await accounts.GetNeedsDefaultAsync(ct))?.FundId;
}

/// <summary>A sponsorship's cash order, before it is executed and while its expense waits in Finance. The total is shown to whoever
/// reads the order, as everywhere in the engine. (Whether the sponsors' pockets cover it is <c>execute-check</c>'s question.)</summary>
internal sealed class GetSpnOrderFundCheckHandler(BeneficiariesDbContext db, IPartyBalanceReader partyBalances, IFundCheckReader funds)
    : IQueryHandler<GetSpnOrderFundCheckQuery, RecordFundCheck?>
{
    public async Task<Result<RecordFundCheck?>> HandleAsync(GetSpnOrderFundCheckQuery query, CancellationToken ct = default)
    {
        DisbursementOrder? order = await db.DisbursementOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == query.Id, ct);
        if (order is null)
        {
            return SponsorErrors.OrderNotFound;
        }

        return order.Kind == OrderKind.Cash && order.Total > 0 && await WaitsAsync(order, ct)
            ? await RecordFundChecks.ReadAsync(funds, order.FundId, order.Id, order.Total, showAmount: true, ct)
            : RecordFundChecks.None;
    }

    private async Task<bool> WaitsAsync(DisbursementOrder order, CancellationToken ct) =>
        order.IsSpent
            ? (await partyBalances.GetDocumentStatesAsync([order.Id], ct)).GetValueOrDefault(order.Id)
                is SponsorshipDocumentState.None or SponsorshipDocumentState.Waiting // None: the outbox hasn't delivered it yet
            : order.Status is OrderStatus.Prepared or OrderStatus.Approved;
}
