namespace Finance.Contracts.Funds;

/// <summary>NWF (owner correction to N1 step 4): an account another module may attach to a record, read inside the
/// caller's own funds. An account outside them answers null - exactly like one that doesn't exist - so a caller can't
/// learn which accounts exist. The caller checks <c>Finance.Transactions.View</c> before asking.</summary>
public interface IAccountDirectory
{
    Task<AccountRef?> GetInScopeAsync(Guid accountId, CancellationToken ct = default);

    /// <summary>The fund every money need is paid from: the active one that serves needs, else the general fund. Org-wide on purpose:
    /// only its id leaves.</summary>
    Task<Guid> GetNeedsFundIdAsync(CancellationToken ct = default);

    /// <summary>The account every money need starts with (setting <c>Finance.Needs.DefaultAccountId</c>), or null when none is
    /// set or it is inactive. Org-wide on purpose: whoever records a need sees its name, never its balance.</summary>
    Task<AccountRef?> GetNeedsDefaultAsync(CancellationToken ct = default);
}

public sealed record AccountRef(Guid Id, string Number, string NameAr, bool IsActive);

/// <summary>NWF: an expense category («بند المصروف») by id - org-wide, names only (categories carry no money). Null when it
/// doesn't exist or isn't an ordinary expense category.</summary>
public interface IExpenseCategoryDirectory
{
    Task<ExpenseCategoryRef?> GetAsync(Guid categoryId, CancellationToken ct = default);

    /// <summary>The seeded category every money need starts with (<c>NEED-AID</c>), or null when it is inactive.</summary>
    Task<ExpenseCategoryRef?> GetNeedsDefaultAsync(CancellationToken ct = default);
}

public sealed record ExpenseCategoryRef(Guid Id, string Code, string NameAr, bool IsActive);
