namespace Hr.Domain;

/// <summary>Lookup, no <c>Entity</c> base - an <c>int identity</c> key and no audit columns,
/// matching the source schema. H1 gap resolution: FR §4.1 declares no permission for this table;
/// admin CRUD is gated on the borrowed <c>Settings.*</c> constants, the read-only picker on
/// <c>HR.Employees.View</c> (see <c>HrPermissions</c> and H9).</summary>
internal sealed class JobTitle
{
    private JobTitle()
    {
    }

    private JobTitle(string nameAr, string? nameEn)
    {
        NameAr = nameAr;
        NameEn = nameEn;
        IsActive = true;
    }

    public int Id { get; private set; }
    public string NameAr { get; private set; } = null!;
    public string? NameEn { get; private set; }
    public bool IsActive { get; private set; }

    public static JobTitle Create(string nameAr, string? nameEn)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new JobTitle(nameAr, nameEn);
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
