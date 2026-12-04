using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;
using Suppliers.Domain;
using Suppliers.Infrastructure;

namespace Suppliers.Application.Features;

internal sealed class GetSupplierLookupValidator : AbstractValidator<GetSupplierLookupQuery>
{
    public GetSupplierLookupValidator()
    {
        RuleFor(q => q.Type).MaximumLength(40);
        RuleFor(q => q.Feature).Must(SupplierFeatures.IsKnown).When(q => q.Feature is not null)
            .WithMessage("قاعدة استخدام غير معروفة.");
        RuleFor(q => q.Search).MaximumLength(100);
        RuleFor(q => q.Ids).Must(ids => ids is null || ids.Count <= 200).WithMessage("200 معرّفاً على الأكثر.");
    }
}

/// <summary>
/// FIX-3 (C8, rev R14): the slim supplier picker for kitchen screens (sponsor, donor and supplier pickers) - id, Arabic
/// name, type and active flag only, never phones, emails, addresses or tax numbers. Gated
/// <c>Inventory.Suppliers.View</c> OR <c>Kitchen.Store.View</c> at the route; <c>GET /api/suppliers</c> (the full record)
/// is back to <c>Inventory.Suppliers.View</c> only. <c>ids</c> resolves exactly those suppliers (active or not - an old
/// document's sponsor still needs its name); otherwise <c>search</c> (Arabic name, LIKE-escaped), <c>type</c>
/// (Donor, Vendor, or a type code - PNK D13: through the type rules; <c>feature</c> = one rule) and <c>activeOnly</c> (default true), 200 at most.
/// </summary>
internal sealed class GetSupplierLookupHandler(SuppliersDbContext db) : IQueryHandler<GetSupplierLookupQuery, IReadOnlyList<SupplierLookupItem>>
{
    public async Task<Result<IReadOnlyList<SupplierLookupItem>>> HandleAsync(GetSupplierLookupQuery query, CancellationToken ct = default)
    {
        IQueryable<Supplier> suppliers = db.Suppliers.AsNoTracking();
        if (query.Ids is { Count: > 0 } ids)
        {
            suppliers = suppliers.Where(s => ids.Contains(s.Id));
        }
        else
        {
            if (query.ActiveOnly)
            {
                suppliers = suppliers.Where(s => s.IsActive);
            }

            if (LikePattern.Contains(query.Search) is { } pattern)
            {
                suppliers = suppliers.Where(s => EF.Functions.ILike(s.NameAr, pattern, LikePattern.EscapeChar));
            }
        }

        // PNK D13: Donor / Vendor / a type code (SupplierTypeRules), and a rule name narrows to the types it allows.
        if (!string.IsNullOrWhiteSpace(query.Type))
        {
            IQueryable<Guid> typeIds = SupplierTypeRules.TypeIdsFor(db, query.Type);
            suppliers = suppliers.Where(s => typeIds.Contains(s.SupplierTypeId));
        }

        if (query.Feature is { } feature)
        {
            IQueryable<Guid> allowed = SupplierTypeRules.AllowedIds(db, feature);
            suppliers = suppliers.Where(s => allowed.Contains(s.SupplierTypeId));
        }

        List<SupplierLookupItem> items = await suppliers
            .OrderBy(s => s.NameAr).ThenBy(s => s.Id)
            .Take(200)
            .Select(s => new SupplierLookupItem(s.Id, s.NameAr, s.Type.Code, s.IsActive, s.SupplierTypeId, s.Type.NameAr))
            .ToListAsync(ct);
        return Result.Success<IReadOnlyList<SupplierLookupItem>>(items);
    }
}
