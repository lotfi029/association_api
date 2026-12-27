using Finance.Contracts;
using Finance.Contracts.Transactions;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Funds;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Ledger;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Transactions;

/// <summary>How a posting is paid for. <paramref name="Rest"/>: what the general fund adds (0 = nothing) to the fund
/// <paramref name="ToFundId"/>.</summary>
internal sealed record FundDecision(decimal Rest, Fund? General, Guid ToFundId, bool BelowZero, bool GeneralBelowZero)
{
    public static readonly FundDecision Plain = new(0m, null, Guid.Empty, false, false);
}

/// <summary>
/// The one answer to "does the fund have enough, and if not, what then" (association_docs#157). A short fund stops the posting with
/// 409 <c>Finance.FundShort</c>, whose extensions carry the figures and what may be offered; the same request with a
/// <see cref="FundConsent"/> then takes the rest from the general fund or goes below zero.
/// <list type="bullet">
/// <item>The offer covers this payment only: missing = needed - max(balance, 0), never an older shortage.</item>
/// <item>A payment takes the rest from the general fund, when the caller may use it and it has enough (or may itself go below
/// zero). A transfer between funds never does. A reversal can't be refused for good: it warns, whatever the fund's setting.</item>
/// <item>A count or bank difference is never asked about: the money is already missing.</item>
/// <item>A program's pocket never goes below zero, whatever takes from it. A payment, a reversal or a difference may take the rest from
/// the general fund; a transfer may not.</item>
/// <item>No figures, and no offer, for a caller who may not see the fund's money.</item>
/// </list>
/// </summary>
internal static class FundCover
{
    /// <summary>After the account locks. Locks every fund the posting touches (and the general one when its money was accepted) in one
    /// sorted statement, the last lock of the order, then reads them: whether they run, and what they have.</summary>
#pragma warning disable AMS0002 // the funds of a document the caller already fund-scope-checked; figures leave only through CanSeeMoney
    public static async Task<Result<FundDecision>> DecideAsync(
        FinanceDbContext db, IFundContext fundContext, FinancialTransaction doc, IReadOnlyList<Posting> postings,
        FundConsentBudget consent, CancellationToken ct)
    {
        var moved = postings.GroupBy(p => p.FundId).ToDictionary(g => g.Key, g => g.Sum(p => p.Amount));
        Guid generalId = await Infrastructure.Parties.PartyAccounts.GeneralFundIdAsync(db, ct);
        Guid[] ids = [.. moved.Keys.Append(generalId).Distinct()];
        await MoneyLedgerEngine.LockFundsAsync(db, consent.FromGeneral ? ids : [.. moved.Keys], ct);

        Dictionary<Guid, Fund> funds = await db.Funds.AsNoTracking().Where(f => ids.Contains(f.Id)).ToDictionaryAsync(f => f.Id, ct);
        if (moved.Keys.Any(id => !funds[id].IsActive))
        {
            return FinanceErrors.FundInactive;
        }

        if (doc.Type == TransactionType.Adjustment && !moved.Any(m => m.Value < 0 && funds[m.Key].IsPocket))
        {
            return FundDecision.Plain with { BelowZero = true };
        }

        Dictionary<Guid, decimal> has = await FundBalances.TotalsAsync(db.MoneyLedger.AsNoTracking().Where(e => ids.Contains(e.FundId)), ct);
        FundShortage? shortage = moved.Where(m => m.Value < 0)
            .Select(m => new FundShortage(funds[m.Key], has.GetValueOrDefault(m.Key), -m.Value))
            .OrderBy(s => s.Fund.Code).FirstOrDefault(s => s.Missing > 0);
        if (shortage is null)
        {
            return FundDecision.Plain;
        }

        // What this same posting puts back in the general fund counts: undoing a transfer to a pocket may need part of it again.
        decimal generalHas = has.GetValueOrDefault(generalId) + moved.GetValueOrDefault(generalId);
        var offer = FundOffer.For(doc.Type, shortage, funds[generalId], generalHas, fundContext);
        if (!offer.Accepts(consent))
        {
            return offer.ToError();
        }

        consent.Spend(shortage.Missing);
        return consent.FromGeneral
            ? new FundDecision(shortage.Missing, funds[generalId], shortage.Fund.Id, false, offer.GeneralBelowZero)
            : FundDecision.Plain with { BelowZero = true };
    }
#pragma warning restore AMS0002

    /// <summary>The question for a press that posts several payments from one fund, asked once for their total before the first of
    /// them. It takes no lock: each posting decides again under its own.</summary>
#pragma warning disable AMS0002 // as DecideAsync; the needs' fund and the general one, figures only through CanSeeMoney
    public static async Task<Result> CheckTotalAsync(
        FinanceDbContext db, IFundContext fundContext, Guid fundId, decimal total, FundConsentBudget consent, CancellationToken ct)
    {
        Guid generalId = await Infrastructure.Parties.PartyAccounts.GeneralFundIdAsync(db, ct);
        Guid[] ids = [fundId, generalId];
        Dictionary<Guid, Fund> funds = await db.Funds.AsNoTracking().Where(f => ids.Contains(f.Id)).ToDictionaryAsync(f => f.Id, ct);
        Dictionary<Guid, decimal> has = await FundBalances.TotalsAsync(db.MoneyLedger.AsNoTracking().Where(e => ids.Contains(e.FundId)), ct);
        FundShortage shortage = new(funds[fundId], has.GetValueOrDefault(fundId), total);
        if (shortage.Missing <= 0)
        {
            return Result.Success();
        }

        var offer = FundOffer.For(TransactionType.Expense, shortage, funds[generalId], has.GetValueOrDefault(generalId), fundContext);
        return offer.Accepts(consent) ? Result.Success() : Result.Failure(offer.ToError());
    }
#pragma warning restore AMS0002

}

/// <summary>A fund that has less than the posting takes.</summary>
internal sealed record FundShortage(Fund Fund, decimal Has, decimal Needed)
{
    public decimal Missing => Needed - Math.Max(Has, 0m);
}

/// <summary>What the caller may do about a <see cref="FundShortage"/>, and the 409 that says so.</summary>
internal sealed record FundOffer(
    FundShortage Short, Fund General, decimal GeneralHas, bool Figures, bool CanTakeRest, bool CanGoBelowZero, string? Reason)
{
    public decimal GeneralAfter => GeneralHas - Short.Missing;

    public bool GeneralBelowZero => GeneralAfter < 0;

    public static FundOffer For(TransactionType type, FundShortage shortage, Fund general, decimal generalHas, IFundContext fundContext)
    {
        bool figures = fundContext.CanSeeMoney(shortage.Fund.Id);
        bool pocket = shortage.Fund.IsPocket;
        bool completes = type == TransactionType.Expense || pocket && type is TransactionType.Reversal or TransactionType.Adjustment;
        string? reason = !completes ? FundShortReasons.NotPayment
            : shortage.Fund.Id == general.Id ? FundShortReasons.IsGeneral
            : !figures || !fundContext.CanSeeMoney(general.Id) ? FundShortReasons.NoAccess
            : generalHas < shortage.Missing && !general.AllowNegative ? FundShortReasons.GeneralShort
            : null;
        return new FundOffer(
            shortage, general, generalHas, figures, reason is null,
            figures && !pocket && (type == TransactionType.Reversal || shortage.Fund.AllowNegative), reason);
    }

    public bool Accepts(FundConsentBudget consent) =>
        consent.Covers(Short.Missing)
        && (consent.FromGeneral ? CanTakeRest && (!GeneralBelowZero || consent.GeneralBelowZero) : CanGoBelowZero);

    /// <summary>The general fund's money is named only to a caller who is offered it, or is told that it has too little.</summary>
    public Error ToError()
    {
        bool general = CanTakeRest || Reason == FundShortReasons.GeneralShort;
        return FinanceErrors.FundShort with
        {
            Extensions = new Dictionary<string, object?>
            {
                ["fundId"] = Short.Fund.Id,
                ["fundName"] = Short.Fund.NameAr,
                ["has"] = Figures ? Short.Has : null,
                ["needed"] = Figures ? Short.Needed : null,
                ["missing"] = Figures ? Short.Missing : null,
                ["after"] = Figures ? Short.Has - Short.Needed : null,
                ["canTakeRest"] = CanTakeRest,
                ["canGoBelowZero"] = CanGoBelowZero,
                ["reason"] = Reason,
                ["generalName"] = General.NameAr,
                ["generalHas"] = general ? GeneralHas : null,
                ["generalAfter"] = general ? GeneralAfter : null,
                ["generalBelowZero"] = CanTakeRest && GeneralBelowZero,
            },
        };
    }
}
