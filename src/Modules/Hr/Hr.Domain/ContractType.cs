using Hr.Domain.Errors;
using SharedKernel;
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

    public static Result<ContractType> Create(string nameAr)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        return new ContractType(nameAr);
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
