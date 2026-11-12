using BuildingBlocks.Messaging;

namespace Suppliers.Contracts;

public sealed record SupplierSummary(
    Guid Id, string NameAr, string SupplierType, string? Phone, string? Email,
    string? Address, string? ContactPerson, string? TaxNumber, string? Notes, bool IsActive,
    // RVF: the active catalogue links, counted in the same query (null without SupplierProducts.View) - the list read one
    // catalogue per supplier before.
    int? CatalogueCount = null);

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
