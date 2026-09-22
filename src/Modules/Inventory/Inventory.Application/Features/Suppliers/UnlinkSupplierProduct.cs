using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Suppliers;
using Inventory.Domain.Errors;
using Inventory.Domain.Suppliers;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Suppliers;

internal sealed class UnlinkSupplierProductValidator : AbstractValidator<UnlinkSupplierProductCommand>
{
    public UnlinkSupplierProductValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.SupplierProducts.Unlink. BR-007: soft delete only - deactivates the link
/// row, never removes it, so <c>ProductBatch.SupplierId</c> history referencing past deliveries
/// stays meaningful.</summary>
internal sealed class UnlinkSupplierProductHandler(InventoryDbContext db) : ICommandHandler<UnlinkSupplierProductCommand>
{
    public async Task<Result> HandleAsync(UnlinkSupplierProductCommand command, CancellationToken ct = default)
    {
        SupplierProduct? link = await db.SupplierProducts.FirstOrDefaultAsync(sp => sp.Id == command.Id, ct);
        if (link is null)
        {
            return Result.Failure(SupplierProductErrors.NotFound);
        }

        link.Deactivate();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
