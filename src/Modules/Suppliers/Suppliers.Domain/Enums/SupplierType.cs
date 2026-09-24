namespace Suppliers.Domain.Enums;

/// <summary>FR-SUP-001. Vendor is a supplier type, not a separate entity (ADR-INV-007) - one
/// screen, filterable by type.</summary>
internal enum SupplierType : byte
{
    Vendor = 1,
    DonorIndividual = 2,
    DonorOrganisation = 3,
    Government = 4,
    Other = 5,
}
