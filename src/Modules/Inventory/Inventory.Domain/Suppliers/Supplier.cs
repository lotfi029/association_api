using Inventory.Domain.Enums;
using SharedKernel;

namespace Inventory.Domain.Suppliers;

/// <summary>FR-SUP-001. ADR-INV-007: Vendor is a <see cref="SupplierType"/> value, not a separate
/// entity - donor and supplier are the same table.</summary>
internal sealed class Supplier : Entity, IAuditable
{
    private Supplier()
    {
    }

    private Supplier(
        string nameAr, string? nameEn, SupplierType supplierType, string? phone, string? email,
        string? address, string? contactPerson, string? taxNumber, string? notes)
    {
        NameAr = nameAr;
        NameEn = nameEn;
        SupplierType = supplierType;
        Phone = phone;
        Email = email;
        Address = address;
        ContactPerson = contactPerson;
        TaxNumber = taxNumber;
        Notes = notes;
    }

    public string NameAr { get; private set; } = null!;
    public string? NameEn { get; private set; }
    public SupplierType SupplierType { get; private set; }
    public string? Phone { get; private set; }
    public string? Email { get; private set; }
    public string? Address { get; private set; }
    public string? ContactPerson { get; private set; }
    public string? TaxNumber { get; private set; }
    public string? Notes { get; private set; }

    public static Supplier Create(
        string nameAr, string? nameEn, SupplierType supplierType, string? phone, string? email,
        string? address, string? contactPerson, string? taxNumber, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new Supplier(nameAr, nameEn, supplierType, phone, email, address, contactPerson, taxNumber, notes);
    }

    public void Update(
        string nameAr, string? nameEn, SupplierType supplierType, string? phone, string? email,
        string? address, string? contactPerson, string? taxNumber, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr;
        NameEn = nameEn;
        SupplierType = supplierType;
        Phone = phone;
        Email = email;
        Address = address;
        ContactPerson = contactPerson;
        TaxNumber = taxNumber;
        Notes = notes;
    }

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
