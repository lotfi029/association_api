using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Suppliers;
using Inventory.Domain.Errors;
using Inventory.Domain.Suppliers;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Suppliers;

internal sealed class SetSupplierActiveValidator : AbstractValidator<SetSupplierActiveCommand>
{
    public SetSupplierActiveValidator() => RuleFor(c => c.Id).NotEmpty();
}

internal sealed class SetSupplierActiveHandler(InventoryDbContext db) : ICommandHandler<SetSupplierActiveCommand>
{
    public async Task<Result> HandleAsync(SetSupplierActiveCommand command, CancellationToken ct = default)
    {
        Supplier? supplier = await db.Suppliers.FirstOrDefaultAsync(s => s.Id == command.Id, ct);
        if (supplier is null)
        {
            return Result.Failure(SupplierErrors.NotFound);
        }

        if (command.IsActive)
        {
            supplier.Activate();
        }
        else
        {
            supplier.Deactivate();
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
