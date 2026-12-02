using BuildingBlocks.Messaging;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;
using Suppliers.Domain;
using Suppliers.Domain.Errors;
using Suppliers.Infrastructure;

namespace Suppliers.Application.Features;

internal sealed class SetSupplierActiveValidator : AbstractValidator<SetSupplierActiveCommand>
{
    public SetSupplierActiveValidator() => RuleFor(c => c.Id).NotEmpty();
}

internal sealed class SetSupplierActiveHandler(SuppliersDbContext db) : ICommandHandler<SetSupplierActiveCommand>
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
            Result deactivated = supplier.Deactivate();
            if (deactivated.IsFailure)
            {
                return deactivated;
            }
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
