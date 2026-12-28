using Finance.Contracts;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Transactions;

/// <summary>What a program's pocket asks of a document that posts on it. A Draft may lack any of it: whoever may post it completes it.
/// (That a pocket never goes below zero is <see cref="FundCover"/>'s.)</summary>
internal static class PocketRules
{
    /// <summary>
    /// <list type="bullet">
    /// <item>Money in names its sponsor. (A stopped sponsor's new money is refused where every party's state is checked.)</item>
    /// <item>Money out by hand, a payment or a transfer, needs the high permission and a reason. The sponsorship engine's own
    /// documents need neither, and neither does a reversal or a difference.</item>
    /// </list>
    /// </summary>
    public static async Task<Result> CheckAsync(
        FinanceDbContext db, IFundContext fundContext, ISupplierDirectory? suppliers, FinancialTransaction doc, CancellationToken ct)
    {
        if (doc.Type is not (TransactionType.Income or TransactionType.Expense or TransactionType.FundTransfer)
            || doc.IsSponsorshipDocument
            || !await db.Funds.ApplyFundScope(fundContext).AnyAsync(f => f.Id == doc.FundId && f.ParentFundId != null, ct))
        {
            return Result.Success();
        }

        if (doc.Type == TransactionType.Income)
        {
            SupplierRef? source = doc.SourceSupplierId is not Guid id ? null
                : suppliers is null ? throw new InvalidOperationException("An income into a pocket is posted only by a caller that passes the supplier directory.")
                : (await suppliers.GetAsync([id], ct)).FirstOrDefault();
            return source is not null && source.Allows(SupplierFeatures.Sponsorship) ? Result.Success() : FinanceErrors.PocketNeedsSponsor;
        }

        return !fundContext.CanTakeFromPockets ? FinanceErrors.PocketNotPermitted
            : string.IsNullOrWhiteSpace(doc.Notes) ? FinanceErrors.PocketReasonRequired
            : Result.Success();
    }

    /// <summary>An account never opens with a pocket's money: a pocket's money comes from its sponsors.</summary>
    public static async Task<Result> CheckOpeningAsync(FinanceDbContext db, IFundContext fundContext, Guid fundId, CancellationToken ct) =>
        await db.Funds.ApplyFundScope(fundContext).AnyAsync(f => f.Id == fundId && f.ParentFundId != null, ct)
            ? FinanceErrors.PocketNeedsSponsor
            : Result.Success();
}
