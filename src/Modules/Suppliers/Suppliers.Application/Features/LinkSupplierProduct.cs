using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;
using Suppliers.Domain;
using Suppliers.Domain.Errors;
using Suppliers.Infrastructure;

namespace Suppliers.Application.Features;

internal sealed class LinkSupplierProductValidator : AbstractValidator<LinkSupplierProductCommand>
{
    public LinkSupplierProductValidator()
    {
        RuleFor(c => c.SupplierId).NotEmpty();
        RuleFor(c => c.ProductId).NotEmpty();
        RuleFor(c => c.SupplierSku).MaximumLength(50);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>Inventory.SupplierProducts.Link. Never preferred on creation - <see cref="SetPreferredSupplierHandler"/>
/// is the only path that sets it, so the partial-unique-index invariant only ever has one place to
/// maintain.
/// <para>
/// <b>split-sup-ben Phase 3:</b> the product-exists check is now <see cref="IProductDirectory.GetAsync"/>
/// (Inventory.Contracts) rather than a direct <c>db.Products.AnyAsync</c> - <c>ProductId</c> is a
/// bare <see cref="Guid"/> with no database foreign key since <c>Product</c> lives in Inventory's
/// own schema (D-SPL-6). <c>ProductErrors.NotFound</c> is a LOCAL copy of Inventory's own
/// <c>Product.NotFound</c> (C4) - identical <c>Code</c>/<c>Description</c>/<c>ErrorType</c>, since
/// the original is <c>internal</c> to <c>Inventory.Domain</c>.
/// </para>
/// </summary>
internal sealed class LinkSupplierProductHandler(SuppliersDbContext db, IProductDirectory productDirectory, ICurrentUser user) : ICommandHandler<LinkSupplierProductCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(LinkSupplierProductCommand command, CancellationToken ct = default)
    {
        if (!await db.Suppliers.AnyAsync(s => s.Id == command.SupplierId, ct))
        {
            return Result.Failure<Guid>(SupplierErrors.NotFound);
        }

        IReadOnlyList<ProductRef> products = await productDirectory.GetAsync([command.ProductId], ct);
        if (products.Count == 0)
        {
            return Result.Failure<Guid>(ProductErrors.NotFound);
        }

        bool alreadyLinked = await db.SupplierProducts
            .AnyAsync(sp => sp.SupplierId == command.SupplierId && sp.ProductId == command.ProductId && sp.IsActive, ct);
        if (alreadyLinked)
        {
            return Result.Failure<Guid>(SupplierProductErrors.AlreadyLinked);
        }

        // association_docs#249: a caller who is not shown the price can't know that sending none would drop it, so the pair keeps
        // what its last link had (unlinking keeps the row). For a caller who is shown it, none means none.
        decimal? price = command.LastKnownUnitValue;
        if (price is null && !StockPriceRule.Shown(user))
        {
            price = await db.SupplierProducts
                .Where(sp => sp.SupplierId == command.SupplierId && sp.ProductId == command.ProductId)
                .OrderByDescending(sp => sp.CreatedAtUtc).ThenByDescending(sp => sp.Id)
                .Select(sp => sp.LastKnownUnitValue).FirstOrDefaultAsync(ct);
        }

        Result<SupplierProduct> linkResult = SupplierProduct.Create(
            command.SupplierId, command.ProductId, command.SupplierSku, price, isPreferred: false, command.Notes);
        if (linkResult.IsFailure)
        {
            return linkResult.Error;
        }

        SupplierProduct link = linkResult.Value!;

        db.SupplierProducts.Add(link);
        await db.SaveChangesAsync(ct);
        return Result.Success(link.Id);
    }
}
