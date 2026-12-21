using Finance.Contracts;
using Finance.Contracts.Funds;
using Finance.Domain.Enums;
using Finance.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure;

/// <summary>NWF: <see cref="IAccountDirectory"/> - one account, fund-scoped (D-FIN-19); out of scope reads as missing.</summary>
internal sealed class AccountDirectory(FinanceDbContext db, IFundContext fundContext) : IAccountDirectory
{
    public async Task<AccountRef?> GetInScopeAsync(Guid accountId, CancellationToken ct = default) =>
        await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext).Where(a => a.Id == accountId)
            .Select(a => new AccountRef(a.Id, a.Number, a.NameAr, a.FundId, a.IsActive)).FirstOrDefaultAsync(ct);
}

/// <summary>NWF: <see cref="IExpenseCategoryDirectory"/> - ordinary expense categories only (Kind Normal: the loan and
/// system kinds are posted by their own engines, never picked by hand).</summary>
internal sealed class ExpenseCategoryDirectory(FinanceDbContext db) : IExpenseCategoryDirectory
{
    public async Task<ExpenseCategoryRef?> GetAsync(Guid categoryId, CancellationToken ct = default) =>
        await db.TransactionCategories.AsNoTracking()
            .Where(c => c.Id == categoryId && c.Direction == CategoryDirection.Expense && c.Kind == CategoryKind.Normal)
            .Select(c => new ExpenseCategoryRef(c.Id, c.Code, c.NameAr, c.IsActive)).FirstOrDefaultAsync(ct);
}
