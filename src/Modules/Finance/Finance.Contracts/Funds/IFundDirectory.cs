namespace Finance.Contracts.Funds;

/// <summary>SPN (sponsorship engine): the funds another module may name - id, code, Arabic name, active. Org-wide by design
/// (a picker of fund names, no balance, no account); fund money stays Finance's.</summary>
public interface IFundDirectory
{
    Task<IReadOnlyList<FundRef>> ListAsync(bool activeOnly, CancellationToken ct = default);

    Task<IReadOnlyList<FundRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);
}

public sealed record FundRef(Guid Id, string Code, string NameAr, bool IsActive);
