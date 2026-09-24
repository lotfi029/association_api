using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Suppliers;
using Inventory.Domain.Enums;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Suppliers;

/// <summary>INV-FIX-4/M4.</summary>
internal sealed class GetSuppliersValidator : AbstractValidator<GetSuppliersQuery>
{
    public GetSuppliersValidator() =>
        RuleFor(q => q.SupplierType).Must(s => EnumInput.TryParseDefined<SupplierType>(s, out _)).When(q => q.SupplierType is not null)
            .WithMessage("'Supplier Type' must be a valid supplier type.");
}

internal sealed class GetSuppliersHandler(InventoryDbContext db) : IQueryHandler<GetSuppliersQuery, IReadOnlyList<SupplierSummary>>
{
    public async Task<Result<IReadOnlyList<SupplierSummary>>> HandleAsync(GetSuppliersQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Suppliers.Supplier> suppliers = db.Suppliers;
        if (!query.IncludeInactive)
        {
            suppliers = suppliers.Where(s => s.IsActive);
        }

        if (query.SupplierType is not null && EnumInput.TryParseDefined(query.SupplierType, out SupplierType type))
        {
            suppliers = suppliers.Where(s => s.SupplierType == type);
        }

        List<SupplierSummary> summaries = await suppliers
            .OrderBy(s => s.NameAr).ThenBy(s => s.Id)
            .Select(s => new SupplierSummary(
                s.Id, s.NameAr, s.NameEn, s.SupplierType.ToString(), s.Phone, s.Email,
                s.Address, s.ContactPerson, s.TaxNumber, s.Notes, s.IsActive))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<SupplierSummary>>(summaries);
    }
}
