namespace Hr.Domain;

/// <summary>Lookup, same shape as <see cref="JobTitle"/> and for the same reason.</summary>
internal sealed class ContractType
{
    private ContractType()
    {
    }

    private ContractType(string nameAr)
    {
        NameAr = nameAr;
        IsActive = true;
    }

    public int Id { get; private set; }
    public string NameAr { get; private set; } = null!;
    public bool IsActive { get; private set; }

    public static ContractType Create(string nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new ContractType(nameAr);
    }

    public void Update(string nameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr;
    }

    /// <summary>BR-007: soft delete only, never a hard delete.</summary>
    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;
}
