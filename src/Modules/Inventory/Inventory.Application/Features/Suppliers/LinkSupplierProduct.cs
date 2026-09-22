using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Suppliers;
using Inventory.Domain.Errors;
using Inventory.Domain.Suppliers;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Suppliers;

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
/// maintain.</summary>
internal sealed class LinkSupplierProductHandler(InventoryDbContext db) : ICommandHandler<LinkSupplierProductCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(LinkSupplierProductCommand command, CancellationToken ct = default)
    {
        if (!await db.Suppliers.AnyAsync(s => s.Id == command.SupplierId, ct))
        {
            return Result.Failure<Guid>(SupplierErrors.NotFound);
        }

        if (!await db.Products.AnyAsync(p => p.Id == command.ProductId, ct))
        {
            return Result.Failure<Guid>(ProductErrors.NotFound);
        }

        bool alreadyLinked = await db.SupplierProducts
            .AnyAsync(sp => sp.SupplierId == command.SupplierId && sp.ProductId == command.ProductId && sp.IsActive, ct);
        if (alreadyLinked)
        {
            return Result.Failure<Guid>(SupplierProductErrors.AlreadyLinked);
        }

        var link = SupplierProduct.Create(
            command.SupplierId, command.ProductId, command.SupplierSku, command.LastKnownUnitValue, isPreferred: false, command.Notes);

        db.SupplierProducts.Add(link);
        await db.SaveChangesAsync(ct);
        return Result.Success(link.Id);
    }
}
