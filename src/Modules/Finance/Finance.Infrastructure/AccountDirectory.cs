using Finance.Contracts;
using Finance.Contracts.Funds;
using Finance.Domain.Categories;
using Finance.Domain.Enums;
using Finance.Domain.Settings;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Parties;
using Finance.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure;

/// <summary>NWF: <see cref="IAccountDirectory"/> - one account, fund-scoped (D-FIN-19); out of scope reads as missing.</summary>
internal sealed class AccountDirectory(FinanceDbContext db, IFundContext fundContext) : IAccountDirectory
{
    public async Task<AccountRef?> GetInScopeAsync(Guid accountId, CancellationToken ct = default) =>
        await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext).Where(a => a.Id == accountId)
            .Select(a => new AccountRef(a.Id, a.Number, a.NameAr, a.IsActive)).FirstOrDefaultAsync(ct);

    public Task<Guid> GetNeedsFundIdAsync(CancellationToken ct = default) => NeedsFund.IdAsync(db, ct);

#pragma warning disable AMS0002 // The needs' default account is one org-wide choice; only its id and name leave Finance, no balance.
    public async Task<AccountRef?> GetNeedsDefaultAsync(CancellationToken ct = default)
    {
        string raw = await FinanceSettingsReader.GetStringAsync(db, FinanceSettingKeys.NeedsDefaultAccountId, FinanceSettingKeys.NoDate, ct);
        return Guid.TryParse(raw, out Guid id)
            ? await db.FinancialAccounts.AsNoTracking().Where(a => a.Id == id && a.IsActive)
                .Select(a => new AccountRef(a.Id, a.Number, a.NameAr, a.IsActive)).FirstOrDefaultAsync(ct)
            : null;
    }
#pragma warning restore AMS0002
}

/// <summary>association_docs#216: the fund a family's money need is paid from - the active one that serves needs, else the general fund.
/// Never the need's stored fund.</summary>
internal static class NeedsFund
{
    public static async Task<Guid> IdAsync(FinanceDbContext db, CancellationToken ct) =>
        await db.Funds.AsNoTracking().Where(f => f.IsActive && f.ServesModule == FundModule.Needs).Select(f => (Guid?)f.Id).FirstOrDefaultAsync(ct)
        ?? await PartyAccounts.GeneralFundIdAsync(db, ct);
}

/// <summary>NWF: <see cref="IExpenseCategoryDirectory"/> - ordinary expense categories only (Kind Normal: the loan and
/// system kinds are posted by their own engines, never picked by hand).</summary>
internal sealed class ExpenseCategoryDirectory(FinanceDbContext db) : IExpenseCategoryDirectory
{
    public async Task<ExpenseCategoryRef?> GetAsync(Guid categoryId, CancellationToken ct = default) =>
        await db.TransactionCategories.AsNoTracking()
            .Where(c => c.Id == categoryId && c.Direction == CategoryDirection.Expense && c.Kind == CategoryKind.Normal)
            .Select(c => new ExpenseCategoryRef(c.Id, c.Code, c.NameAr, c.IsActive)).FirstOrDefaultAsync(ct);

    public async Task<ExpenseCategoryRef?> GetNeedsDefaultAsync(CancellationToken ct = default) =>
        await db.TransactionCategories.AsNoTracking()
            .Where(c => c.Code == TransactionCategory.SystemCodes.NeedAid && c.IsActive)
            .Select(c => new ExpenseCategoryRef(c.Id, c.Code, c.NameAr, c.IsActive)).FirstOrDefaultAsync(ct);
}
