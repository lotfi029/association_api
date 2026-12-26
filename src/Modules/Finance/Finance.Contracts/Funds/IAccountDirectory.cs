namespace Finance.Contracts.Funds;

/// <summary>NWF (owner correction to N1 step 4): an account another module may attach to a record, read inside the
/// caller's own funds. An account outside them answers null - exactly like one that doesn't exist - so a caller can't
/// learn which accounts exist. The caller checks <c>Finance.Transactions.View</c> before asking.</summary>
public interface IAccountDirectory
{
    Task<AccountRef?> GetInScopeAsync(Guid accountId, CancellationToken ct = default);

    /// <summary>The fund the account belongs to today, or null when there is no such account. Org-wide on purpose: for a record
    /// that already names the account to whoever reads it; only the fund's id leaves.</summary>
    Task<Guid?> GetFundIdAsync(Guid accountId, CancellationToken ct = default);

    /// <summary>The account every money need starts with (setting <c>Finance.Needs.DefaultAccountId</c>), or null when none is
    /// set or it is inactive. Org-wide on purpose: whoever records a need sees its name, never its balance.</summary>
    Task<AccountRef?> GetNeedsDefaultAsync(CancellationToken ct = default);
}

public sealed record AccountRef(Guid Id, string Number, string NameAr, Guid FundId, bool IsActive);

/// <summary>NWF: an expense category («بند المصروف») by id - org-wide, names only (categories carry no money). Null when it
/// doesn't exist or isn't an ordinary expense category.</summary>
public interface IExpenseCategoryDirectory
{
    Task<ExpenseCategoryRef?> GetAsync(Guid categoryId, CancellationToken ct = default);

    /// <summary>The seeded category every money need starts with (<c>NEED-AID</c>), or null when it is inactive.</summary>
    Task<ExpenseCategoryRef?> GetNeedsDefaultAsync(CancellationToken ct = default);
}

public sealed record ExpenseCategoryRef(Guid Id, string Code, string NameAr, bool IsActive);
