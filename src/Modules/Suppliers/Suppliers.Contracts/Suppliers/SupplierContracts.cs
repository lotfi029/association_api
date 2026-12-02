using BuildingBlocks.Messaging;

namespace Suppliers.Contracts;

public sealed record SupplierSummary(
    Guid Id, string NameAr, string SupplierType, string? Phone, string? Email,
    string? Address, string? ContactPerson, string? TaxNumber, string? Notes, bool IsActive,
    // RVF: the active catalogue links, counted in the same query (null without SupplierProducts.View) - the list read one
    // catalogue per supplier before.
    int? CatalogueCount = null,
    // KPW: the seeded «الجمعية» supplier - it can't be deactivated or change type.
    bool IsSystem = false);

/// <summary>KPW (2026-12-02): the system supplier «الجمعية», seeded once by migration. A purchase order with no supplier
/// names it.</summary>
public static class SystemSuppliers
{
    public static readonly Guid Association = new("019ad5c0-0000-7000-8000-00000000a551");
    public const string AssociationNameAr = "الجمعية";
}

public sealed record GetSuppliersQuery(bool IncludeInactive, string? SupplierType, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<SupplierSummary>>;

/// <summary>FIX-3 (C8): the slim picker row - no contact or tax details.</summary>
public sealed record SupplierLookupItem(Guid Id, string NameAr, string SupplierType, bool IsActive);

/// <summary>FIX-3 (C8): <see cref="Ids"/> resolves exactly those; otherwise <see cref="Search"/> / <see cref="ActiveOnly"/>.
/// <see cref="Type"/>: Donor (both donor types), Vendor, or one supplier type.</summary>
public sealed record GetSupplierLookupQuery(string? Search, IReadOnlyList<Guid>? Ids, string? Type, bool ActiveOnly) : IQuery<IReadOnlyList<SupplierLookupItem>>;

public sealed record CreateSupplierCommand(
    string NameAr, string SupplierType, string? Phone, string? Email,
    string? Address, string? ContactPerson, string? TaxNumber, string? Notes) : ICommand<Guid>;

public sealed record UpdateSupplierCommand(
    Guid Id, string NameAr, string SupplierType, string? Phone, string? Email,
    string? Address, string? ContactPerson, string? TaxNumber, string? Notes) : ICommand;

public sealed record SetSupplierActiveCommand(Guid Id, bool IsActive) : ICommand;
