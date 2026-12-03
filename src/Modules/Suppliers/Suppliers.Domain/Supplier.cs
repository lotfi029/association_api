using SharedKernel;
using Suppliers.Domain.Enums;
using Suppliers.Domain.Errors;

namespace Suppliers.Domain;

/// <summary>FR-SUP-001. ADR-INV-007: Vendor is a <see cref="SupplierType"/> value, not a separate
/// entity - donor and supplier are the same table.</summary>
internal sealed class Supplier : Entity, IAuditable
{
    private Supplier()
    {
    }

    private Supplier(
        string nameAr, SupplierType supplierType, string? phone, string? email,
        string? address, string? contactPerson, string? taxNumber, string? notes)
    {
        NameAr = nameAr;
        SupplierType = supplierType;
        Phone = phone;
        Email = email;
        Address = address;
        ContactPerson = contactPerson;
        TaxNumber = taxNumber;
        Notes = notes;
    }

    public string NameAr { get; private set; } = null!;
    public SupplierType SupplierType { get; private set; }
    public string? Phone { get; private set; }
    public string? Email { get; private set; }
    public string? Address { get; private set; }
    public string? ContactPerson { get; private set; }
    public string? TaxNumber { get; private set; }
    public string? Notes { get; private set; }

    /// <summary>KPW: the seeded «الجمعية» supplier (migration only - never created through the API).</summary>
    public bool IsSystem { get; private set; }

    public static Result<Supplier> Create(
        string nameAr, SupplierType supplierType, string? phone, string? email,
        string? address, string? contactPerson, string? taxNumber, string? notes)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        return new Supplier(nameAr, supplierType, phone, email, address, contactPerson, taxNumber, notes);
    }

    public Result Update(
        string nameAr, SupplierType supplierType, string? phone, string? email,
        string? address, string? contactPerson, string? taxNumber, string? notes)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        if (IsSystem && supplierType != SupplierType)
        {
            return SupplierErrors.SystemLocked;
        }

        NameAr = nameAr;
        SupplierType = supplierType;
        Phone = phone;
        Email = email;
        Address = address;
        ContactPerson = contactPerson;
        TaxNumber = taxNumber;
        Notes = notes;
        return Result.Success();
    }

    public Result Deactivate()
    {
        if (IsSystem)
        {
            return SupplierErrors.SystemLocked;
        }

        SetActive(false);
        return Result.Success();
    }

    public void Activate() => SetActive(true);
}
