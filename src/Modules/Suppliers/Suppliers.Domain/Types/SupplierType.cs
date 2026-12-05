using SharedKernel;
using Suppliers.Domain.Errors;

namespace Suppliers.Domain.Types;

/// <summary>PNK D13: a supplier type is a row the user manages (it replaced the fixed enum). The five seeded rows keep the
/// old enum names as their codes (<c>Vendor</c>, <c>DonorIndividual</c>, …) so existing clients and filters still work;
/// a type added later gets <c>ST-0006</c> and up. What a type may be used for is a <see cref="SupplierTypeRule"/>.</summary>
internal sealed class SupplierType : Entity, IAuditable
{
    public static readonly Guid VendorId = new("019ae000-0000-7000-8000-000000005701");
    public static readonly Guid DonorIndividualId = new("019ae000-0000-7000-8000-000000005702");
    public static readonly Guid DonorOrganisationId = new("019ae000-0000-7000-8000-000000005703");
    public static readonly Guid GovernmentId = new("019ae000-0000-7000-8000-000000005704");
    public static readonly Guid OtherId = new("019ae000-0000-7000-8000-000000005705");

    private SupplierType()
    {
    }

    private SupplierType(string code, string nameAr, int sortOrder)
    {
        Code = code;
        NameAr = nameAr;
        SortOrder = sortOrder;
    }

    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public int SortOrder { get; private set; }

    public static Result<SupplierType> Create(string code, string nameAr, int sortOrder)
    {
        if (DomainErrors.Blank(code))
        {
            return DomainErrors.ValueRequired;
        }

        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        if (sortOrder < 1)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new SupplierType(code, nameAr.Trim(), sortOrder);
    }

    public Result Update(string nameAr, int sortOrder)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        if (sortOrder < 1)
        {
            return DomainErrors.ValueOutOfRange;
        }

        NameAr = nameAr.Trim();
        SortOrder = sortOrder;
        return Result.Success();
    }

    public void MoveTo(int sortOrder) => SortOrder = sortOrder;

    public void SetActiveFlag(bool isActive) => SetActive(isActive);

    /// <summary>The comparison key for a unique name: spaces folded, lower case.</summary>
    public static string Normalize(string name) =>
        string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
}

/// <summary>PNK D13: one feature (<c>SupplierFeatures</c>) allows one type. Replaced as a whole set per feature (a
/// configuration row - a recorded BR-007 exception, like an override reset).</summary>
internal sealed class SupplierTypeRule
{
    private SupplierTypeRule()
    {
    }

    public SupplierTypeRule(string feature, Guid supplierTypeId)
    {
        Feature = feature;
        SupplierTypeId = supplierTypeId;
    }

    public string Feature { get; private set; } = null!;
    public Guid SupplierTypeId { get; private set; }
}
