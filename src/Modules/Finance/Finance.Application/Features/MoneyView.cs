using BuildingBlocks;
using Finance.Contracts;
using Finance.Infrastructure.Access;

namespace Finance.Application.Features;

/// <summary>
/// How a read of a family's or a sponsor's money shows amounts. ONE decision per request, made on the server:
/// <list type="bullet">
/// <item>with <c>Finance.Transactions.View</c> (a holder of both permissions included): amounts shown, every money read
/// fund-scoped (<c>ApplyFundScope</c>) - funds out of scope are left out;</item>
/// <item>without it (only <c>Beneficiaries.Sponsorships.View</c>): no fund scope (such a caller has no fund access rows, so a
/// scoped read would show everyone at zero) and every amount null - never zero. Structure (documents, dates, numbers) is shown.</item>
/// </list>
/// </summary>
internal sealed record MoneyView(bool Money, IFundContext FundContext)
{
    public static MoneyView For(ICurrentUser user, IFundContext fundContext) =>
        new(user.HasPermission(FinancePermissions.Transactions.View), fundContext);

    /// <summary>Fund-scoped with amounts: for a read whose route already requires a permission that shows amounts
    /// (<c>Finance.Reports.View</c>).</summary>
    public static MoneyView FundScopedWithAmounts(IFundContext fundContext) => new(true, fundContext);

    public decimal? Amount(decimal value) => Money ? value : null;
}
