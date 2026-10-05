using BuildingBlocks.Messaging;
using Finance.Contracts;
using Finance.Contracts.Assets;
using Finance.Domain.Enums;
using Finance.Domain.Settings;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Assets;

/// <summary>
/// Finance.Assets.Manage. R2-FIX-1 (A-4): the purchases an asset can be created from - the predicate of
/// <see cref="CreateAssetHandler"/>'s purchase branch as a list: an approved Expense of a Kind AssetPurchase category, not
/// reversed and with no live reversal, in the caller's funds (optionally one fund), not yet used by an active asset.
/// Below-MinValue purchases are listed with <c>MeetsMinValue</c> false. Newest first.
/// </summary>
internal sealed class GetAssetPurchaseCandidatesHandler(FinanceDbContext db, IFundContext fundContext)
    : IQueryHandler<GetAssetPurchaseCandidatesQuery, IReadOnlyList<AssetPurchaseCandidate>>
{
    public async Task<Result<IReadOnlyList<AssetPurchaseCandidate>>> HandleAsync(GetAssetPurchaseCandidatesQuery query, CancellationToken ct = default)
    {
        decimal min = await FinanceSettingsReader.GetDecimalAsync(db, FinanceSettingKeys.AssetsMinValue, 5000m, ct);
        var rows = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => t.Type == TransactionType.Expense && t.Status == TransactionStatus.Approved && t.ReversedByTransactionId == null
                && (query.FundId == null || t.FundId == query.FundId)
                && !db.FinancialTransactions.Any(r => r.ReversesTransactionId == t.Id
                    && r.Status != TransactionStatus.Rejected && r.Status != TransactionStatus.Cancelled)
                && !db.FixedAssets.ApplyFundScope(fundContext).Any(a => a.IsActive && a.PurchaseTransactionId == t.Id))
            .Join(db.TransactionCategories.Where(c => c.Kind == CategoryKind.AssetPurchase), t => t.CategoryId, c => c.Id, (t, c) => new { t, Category = c.NameAr })
            .Join(db.Funds.ApplyFundScope(fundContext), x => x.t.FundId, f => f.Id, (x, f) => new { x.t, x.Category, Fund = f.NameAr })
            .OrderByDescending(x => x.t.Date).ThenByDescending(x => x.t.Number)
            .Select(x => new { x.t.Id, x.t.Number, x.t.Date, x.t.Amount, x.t.FundId, x.Fund, x.t.CategoryId, x.Category, x.t.PayeeText, x.t.Notes })
            .ToListAsync(ct);
        return Result.Success<IReadOnlyList<AssetPurchaseCandidate>>([.. rows.Select(r => new AssetPurchaseCandidate(
            r.Id, r.Number, r.Date, r.Amount, r.FundId, r.Fund, r.CategoryId, r.Category, r.PayeeText, r.Notes, r.Amount >= min))]);
    }
}
