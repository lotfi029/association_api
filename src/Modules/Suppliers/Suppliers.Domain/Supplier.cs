using SharedKernel;
using Suppliers.Domain.Errors;
using Suppliers.Domain.Types;

namespace Suppliers.Domain;

/// <summary>FR-SUP-001. ADR-INV-007: donor and supplier are the same table. PNK D13: the type is a row of
/// <see cref="Types.SupplierType"/> (user-managed); what it may be used for is decided by the type rules.</summary>
internal sealed class Supplier : Entity, IAuditable
{
    private Supplier()
    {
    }

    private Supplier(
        string nameAr, Guid supplierTypeId, string? phone, string? email,
        string? address, string? contactPerson, string? taxNumber, string? notes)
    {
        NameAr = nameAr;
        SupplierTypeId = supplierTypeId;
        Phone = phone;
        Email = email;
        Address = address;
        ContactPerson = contactPerson;
        TaxNumber = taxNumber;
        Notes = notes;
    }

    public string NameAr { get; private set; } = null!;
    public Guid SupplierTypeId { get; private set; }
    public SupplierType Type { get; private set; } = null!;
    public string? Phone { get; private set; }
    public string? Email { get; private set; }
    public string? Address { get; private set; }
    public string? ContactPerson { get; private set; }
    public string? TaxNumber { get; private set; }
    public string? Notes { get; private set; }

    /// <summary>KPW: the seeded «الجمعية» supplier (migration only - never created through the API).</summary>
    public bool IsSystem { get; private set; }

    public static Result<Supplier> Create(
        string nameAr, Guid supplierTypeId, string? phone, string? email,
        string? address, string? contactPerson, string? taxNumber, string? notes)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        if (supplierTypeId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return new Supplier(nameAr, supplierTypeId, phone, email, address, contactPerson, taxNumber, notes);
    }

    public Result Update(
        string nameAr, Guid supplierTypeId, string? phone, string? email,
        string? address, string? contactPerson, string? taxNumber, string? notes)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        if (supplierTypeId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (IsSystem && supplierTypeId != SupplierTypeId)
        {
            return SupplierErrors.SystemLocked;
        }

        NameAr = nameAr;
        SupplierTypeId = supplierTypeId;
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
