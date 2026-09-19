namespace Hr.Domain;

/// <summary>Lookup, same shape as <see cref="JobTitle"/> and for the same reason.</summary>
internal sealed class ContractType
{
    private ContractType()
    {
    }

    private ContractType(string nameAr, string? nameEn)
    {
        NameAr = nameAr;
        NameEn = nameEn;
        IsActive = true;
    }

    public int Id { get; private set; }
    public string NameAr { get; private set; } = null!;
    public string? NameEn { get; private set; }
    public bool IsActive { get; private set; }

    public static ContractType Create(string nameAr, string? nameEn)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new ContractType(nameAr, nameEn);
    }

    public void Update(string nameAr, string? nameEn)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr;
        NameEn = nameEn;
    }

    /// <summary>BR-007: soft delete only, never a hard delete.</summary>
    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;
}
