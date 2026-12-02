using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;
using Suppliers.Domain;
using Suppliers.Domain.Enums;
using Suppliers.Infrastructure;

namespace Suppliers.Application.Features;

/// <summary>INV-FIX-4/M4.</summary>
internal sealed class GetSuppliersValidator : AbstractValidator<GetSuppliersQuery>
{
    public GetSuppliersValidator() =>
        RuleFor(q => q.SupplierType).Must(s => EnumInput.TryParseDefined<SupplierType>(s, out _)).When(q => q.SupplierType is not null)
            .WithMessage("'Supplier Type' must be a valid supplier type.");
}

internal sealed class GetSuppliersHandler(SuppliersDbContext db, ICurrentUser currentUser) : IQueryHandler<GetSuppliersQuery, IReadOnlyList<SupplierSummary>>
{
    public async Task<Result<IReadOnlyList<SupplierSummary>>> HandleAsync(GetSuppliersQuery query, CancellationToken ct = default)
    {
        IQueryable<Supplier> suppliers = db.Suppliers;
        if (!query.IncludeInactive)
        {
            suppliers = suppliers.Where(s => s.IsActive);
        }

        if (query.SupplierType is not null && EnumInput.TryParseDefined(query.SupplierType, out SupplierType type))
        {
            suppliers = suppliers.Where(s => s.SupplierType == type);
        }

        bool catalogue = currentUser.HasPermission(SuppliersPermissions.SupplierProducts.View);
        PagedList<SupplierSummary> summaries = await suppliers
            .OrderBy(s => s.NameAr).ThenBy(s => s.Id)
            .Select(s => new SupplierSummary(
                s.Id, s.NameAr, s.SupplierType.ToString(), s.Phone, s.Email,
                s.Address, s.ContactPerson, s.TaxNumber, s.Notes, s.IsActive,
                catalogue ? db.SupplierProducts.Count(p => p.SupplierId == s.Id && p.IsActive) : null, s.IsSystem))
            .ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging (review decision 5)

        return Result.Success<IReadOnlyList<SupplierSummary>>(summaries);
    }
}

/// <summary>RV6 (review decision 5): optional page/pageSize - absent means the whole list.</summary>
internal sealed class GetSuppliersPagingValidator : AbstractValidator<GetSuppliersQuery>
{
    public GetSuppliersPagingValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}
