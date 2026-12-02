namespace Finance.Contracts.Funds;

/// <summary>SPN (sponsorship engine): the funds another module may name - id, code, Arabic name, active. Org-wide by design
/// (a picker of fund names, no balance, no account); fund money stays Finance's.</summary>
public interface IFundDirectory
{
    Task<IReadOnlyList<FundRef>> ListAsync(bool activeOnly, CancellationToken ct = default);

    Task<IReadOnlyList<FundRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    /// <summary>KPW: the two system funds a warehouse defaults to - the general fund (a main warehouse) and the Kitchen fund
    /// (a kitchen store). Null when not seeded yet.</summary>
    Task<SystemFundIds> GetSystemFundsAsync(CancellationToken ct = default);
}

public sealed record SystemFundIds(Guid? General, Guid? Kitchen);

public sealed record FundRef(Guid Id, string Code, string NameAr, bool IsActive);
