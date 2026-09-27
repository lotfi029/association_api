using BuildingBlocks.Messaging;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;
using Suppliers.Domain;
using Suppliers.Domain.Errors;
using Suppliers.Infrastructure;

namespace Suppliers.Application.Features;

internal sealed class UnlinkSupplierProductValidator : AbstractValidator<UnlinkSupplierProductCommand>
{
    public UnlinkSupplierProductValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.SupplierProducts.Unlink. BR-007: soft delete only - deactivates the link
/// row, never removes it, so Inventory's own <c>ProductBatch.SupplierId</c> history referencing
/// past deliveries stays meaningful. B1.2-5: also clears <see cref="SupplierProduct.IsPreferred"/> -
/// an unlinked (deactivated) link must never still read as the product's preferred supplier.</summary>
internal sealed class UnlinkSupplierProductHandler(SuppliersDbContext db) : ICommandHandler<UnlinkSupplierProductCommand>
{
    public async Task<Result> HandleAsync(UnlinkSupplierProductCommand command, CancellationToken ct = default)
    {
        SupplierProduct? link = await db.SupplierProducts.FirstOrDefaultAsync(sp => sp.Id == command.Id, ct);
        if (link is null)
        {
            return Result.Failure(SupplierProductErrors.NotFound);
        }

        link.SetPreferred(false);
        link.Deactivate();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
