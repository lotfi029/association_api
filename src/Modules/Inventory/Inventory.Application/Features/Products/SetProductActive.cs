using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Products;
using Inventory.Domain.Errors;
using Inventory.Domain.Products;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Products;

internal sealed class SetProductActiveValidator : AbstractValidator<SetProductActiveCommand>
{
    public SetProductActiveValidator() => RuleFor(c => c.Id).NotEmpty();
}

internal sealed class SetProductActiveHandler(InventoryDbContext db) : ICommandHandler<SetProductActiveCommand>
{
    public async Task<Result> HandleAsync(SetProductActiveCommand command, CancellationToken ct = default)
    {
        Product? product = await db.Products.FirstOrDefaultAsync(p => p.Id == command.Id, ct);
        if (product is null)
        {
            return Result.Failure(ProductErrors.NotFound);
        }

        if (command.IsActive)
        {
            product.Activate();
        }
        else
        {
            product.Deactivate();
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
