using Finance.Contracts;
using Finance.Domain.Accounts;
using Finance.Domain.Funds;
using Finance.Domain.Reconciliations;
using Finance.Domain.Sponsorships;
using Finance.Domain.Transactions;

namespace Finance.Infrastructure.Access;

/// <summary>
/// D-FIN-19: one overload per fund-scoped set, the <c>KitchenScopeExtensions</c> shape. A caller with
/// <c>Finance.Funds.AllFunds</c> sees everything; anyone else sees only the funds they have a <c>fin.FundAccess</c> row for
/// - and a caller with neither sees nothing (no self fallback). A transfer is visible when either side's fund is in scope
/// (plan §4); approving one needs both, which <c>TransactionApproval</c> checks separately.
/// <para>
/// AMS0002 watches <c>FinancialAccount</c>, <c>FinancialTransaction</c>, <c>MoneyLedgerEntry</c>, <c>Sponsorship</c> and
/// <c>Reconciliation</c>: a method that reads one of them must call <c>ApplyFundScope</c> or
/// <c>FundScopeGuard.EnsureFundInScopeAsync</c>. Child tables (installments, allocations, history, cash-count lines, cleared
/// items) are read only through a parent that was scoped this way.
/// </para>
/// </summary>
internal static class FundScopeExtensions
{
    public static IQueryable<Fund> ApplyFundScope(this IQueryable<Fund> query, IFundContext fundContext) =>
        fundContext.HasAllFunds ? query : query.Where(f => fundContext.AccessibleFundIds.Contains(f.Id));

    public static IQueryable<FinancialAccount> ApplyFundScope(this IQueryable<FinancialAccount> query, IFundContext fundContext) =>
        fundContext.HasAllFunds ? query : query.Where(a => fundContext.AccessibleFundIds.Contains(a.FundId));

    public static IQueryable<FinancialTransaction> ApplyFundScope(this IQueryable<FinancialTransaction> query, IFundContext fundContext) =>
        fundContext.HasAllFunds
            ? query
            : query.Where(t => fundContext.AccessibleFundIds.Contains(t.FundId)
                || t.ToFundId != null && fundContext.AccessibleFundIds.Contains(t.ToFundId.Value));

    public static IQueryable<MoneyLedgerEntry> ApplyFundScope(this IQueryable<MoneyLedgerEntry> query, IFundContext fundContext) =>
        fundContext.HasAllFunds ? query : query.Where(e => fundContext.AccessibleFundIds.Contains(e.FundId));

    public static IQueryable<Sponsorship> ApplyFundScope(this IQueryable<Sponsorship> query, IFundContext fundContext) =>
        fundContext.HasAllFunds ? query : query.Where(s => fundContext.AccessibleFundIds.Contains(s.FundId));

    public static IQueryable<Reconciliation> ApplyFundScope(this IQueryable<Reconciliation> query, IFundContext fundContext) =>
        fundContext.HasAllFunds ? query : query.Where(r => fundContext.AccessibleFundIds.Contains(r.FundId));
}
