using Finance.Contracts;
using Finance.Contracts.Funds;
using Finance.Domain.Categories;
using Finance.Domain.Enums;
using Finance.Domain.Settings;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure;

/// <summary>NWF: <see cref="IAccountDirectory"/> - one account, fund-scoped (D-FIN-19); out of scope reads as missing.</summary>
internal sealed class AccountDirectory(FinanceDbContext db, IFundContext fundContext) : IAccountDirectory
{
    public async Task<AccountRef?> GetInScopeAsync(Guid accountId, CancellationToken ct = default) =>
        await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext).Where(a => a.Id == accountId)
            .Select(a => new AccountRef(a.Id, a.Number, a.NameAr, a.IsActive)).FirstOrDefaultAsync(ct);

    public Task<Guid> GetNeedsFundIdAsync(CancellationToken ct = default) => ModuleFund.IdAsync(db, FundModule.Needs, ct);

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

/// <summary>The fund a module's documents land on: the active one that serves it, else the general fund. The only place that decides it -
/// never a fund a warehouse, an order, a production line or a need still stores.</summary>
internal static class ModuleFund
{
    public static async Task<Guid> IdAsync(FinanceDbContext db, FundModule module, CancellationToken ct) =>
        await db.Funds.AsNoTracking().Where(f => f.IsActive && f.ServesModule == module).Select(f => (Guid?)f.Id).FirstOrDefaultAsync(ct)
        ?? await GeneralIdAsync(db, ct);

    /// <summary>The system General fund.</summary>
    public static Task<Guid> GeneralIdAsync(FinanceDbContext db, CancellationToken ct) =>
        db.Funds.AsNoTracking().Where(f => f.Kind == FundKind.General && f.IsSystem).Select(f => f.Id).FirstAsync(ct);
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
