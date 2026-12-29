using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Validation;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;
using Suppliers.Domain;
using Suppliers.Infrastructure;

namespace Suppliers.Application.Features;

/// <summary>INV-FIX-4/M4.</summary>
internal sealed class GetSuppliersValidator : AbstractValidator<GetSuppliersQuery>
{
    public GetSuppliersValidator()
    {
        RuleFor(q => q.SupplierType).MaximumLength(40);
        RuleFor(q => q.Search).MaximumLength(100);
    }
}

internal sealed class GetSuppliersHandler(SuppliersDbContext db, ICurrentUser currentUser) : IQueryHandler<GetSuppliersQuery, IReadOnlyList<SupplierSummary>>
{
    public async Task<Result<IReadOnlyList<SupplierSummary>>> HandleAsync(GetSuppliersQuery query, CancellationToken ct = default)
    {
        IQueryable<Supplier> suppliers = db.Suppliers;
        if (query.Active is { } active)
        {
            suppliers = suppliers.Where(s => s.IsActive == active);
        }
        else if (!query.IncludeInactive)
        {
            suppliers = suppliers.Where(s => s.IsActive);
        }

        if (LikePattern.Contains(query.Search) is { } name)
        {
            // A phone is stored as it was typed («010 1234-5678»), so its separators count on neither side. A search of
            // separators alone looks at the names only.
            string? phone = LikePattern.Contains(query.Search!.Replace(" ", "").Replace("-", "").Replace("(", "").Replace(")", "").Replace(".", ""));
            suppliers = phone is null
                ? suppliers.Where(s => EF.Functions.ILike(s.NameAr, name, LikePattern.EscapeChar))
                : suppliers.Where(s => EF.Functions.ILike(s.NameAr, name, LikePattern.EscapeChar)
                    || s.Phone != null && EF.Functions.ILike(
                        s.Phone.Replace(" ", "").Replace("-", "").Replace("(", "").Replace(")", "").Replace(".", ""), phone, LikePattern.EscapeChar));
        }

        // PNK D13: a type code, Donor / Vendor, or a rule name (SupplierTypeRules); an unknown word matches nothing.
        if (!string.IsNullOrWhiteSpace(query.SupplierType))
        {
            IQueryable<Guid> typeIds = SupplierTypeRules.TypeIdsFor(db, query.SupplierType);
            suppliers = suppliers.Where(s => typeIds.Contains(s.SupplierTypeId));
        }

        bool catalogue = currentUser.HasPermission(SuppliersPermissions.SupplierProducts.View);
        PagedList<SupplierSummary> summaries = await suppliers
            .OrderBy(s => s.NameAr).ThenBy(s => s.Id)
            .Select(s => new SupplierSummary(
                s.Id, s.NameAr, s.Type.Code, s.Phone, s.Email,
                s.Address, s.ContactPerson, s.TaxNumber, s.Notes, s.IsActive,
                catalogue ? db.SupplierProducts.Count(p => p.SupplierId == s.Id && p.IsActive) : null, s.IsSystem,
                s.SupplierTypeId, s.Type.NameAr))
            .ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging (review decision 5)

        return Result.Success<IReadOnlyList<SupplierSummary>>(summaries);
    }
}

/// <summary>RV6 (review decision 5): optional page/pageSize - absent means the whole list.</summary>
internal sealed class GetSuppliersPagingValidator : AbstractValidator<GetSuppliersQuery>
{
    public GetSuppliersPagingValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}
