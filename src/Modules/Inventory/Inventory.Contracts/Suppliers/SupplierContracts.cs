using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Suppliers;

public sealed record SupplierSummary(
    Guid Id, string NameAr, string? NameEn, string SupplierType, string? Phone, string? Email,
    string? Address, string? ContactPerson, string? TaxNumber, string? Notes, bool IsActive);

public sealed record GetSuppliersQuery(bool IncludeInactive, string? SupplierType) : IQuery<IReadOnlyList<SupplierSummary>>;

public sealed record CreateSupplierCommand(
    string NameAr, string? NameEn, string SupplierType, string? Phone, string? Email,
    string? Address, string? ContactPerson, string? TaxNumber, string? Notes) : ICommand<Guid>;

public sealed record UpdateSupplierCommand(
    Guid Id, string NameAr, string? NameEn, string SupplierType, string? Phone, string? Email,
    string? Address, string? ContactPerson, string? TaxNumber, string? Notes) : ICommand;

public sealed record SetSupplierActiveCommand(Guid Id, bool IsActive) : ICommand;
