namespace Finance.Contracts.Funds;

/// <summary>SPN (sponsorship engine): the funds another module may name - id, code, Arabic name, active. Org-wide by design
/// (a picker of fund names, no balance, no account); fund money stays Finance's.</summary>
public interface IFundDirectory
{
    Task<IReadOnlyList<FundRef>> ListAsync(bool activeOnly, CancellationToken ct = default);

    Task<IReadOnlyList<FundRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    /// <summary>The fund that pays for a purchase: the active one that serves the kitchen or the store, else the general fund. The same
    /// answer Finance gives when it records the receipt's expense. Its name only, for any caller.</summary>
    Task<FundRef?> GetForPurchasesAsync(bool forKitchen, CancellationToken ct = default);
}

public sealed record FundRef(Guid Id, string Code, string NameAr, bool IsActive);
