using Hr.Domain.Errors;
using SharedKernel;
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

    private JobTitle(string nameAr)
    {
        NameAr = nameAr;
        IsActive = true;
    }

    public int Id { get; private set; }
    public string NameAr { get; private set; } = null!;
    public bool IsActive { get; private set; }

    public static Result<JobTitle> Create(string nameAr)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        return new JobTitle(nameAr);
    }

    public Result Update(string nameAr)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        NameAr = nameAr;

        return Result.Success();
    }

    /// <summary>BR-007: soft delete only, never a hard delete.</summary>
    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;
}
