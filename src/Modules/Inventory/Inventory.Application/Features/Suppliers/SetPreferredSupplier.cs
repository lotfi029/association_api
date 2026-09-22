using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Suppliers;
using Inventory.Domain.Errors;
using Inventory.Domain.Suppliers;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Suppliers;

internal sealed class SetPreferredSupplierValidator : AbstractValidator<SetPreferredSupplierCommand>
{
    public SetPreferredSupplierValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>
/// Inventory.SupplierProducts.SetPreferred. Clears any other preferred link for the same product
/// in the same (ambient - <c>DomainEventDispatchDecorator</c> already owns one per command)
/// transaction: <c>ExecuteUpdateAsync</c> runs its clearing statement immediately, strictly
/// before the later <c>SaveChangesAsync</c> that sets this row's own <c>IsPreferred</c>, so no two
/// rows are ever preferred at once and the partial unique index on
/// <c>SupplierProducts.ProductId</c> is never violated at any single-statement check. Not a
/// manually opened transaction - this handler already runs inside the decorator's own ambient
/// one; opening a second would throw.
/// </summary>
internal sealed class SetPreferredSupplierHandler(InventoryDbContext db) : ICommandHandler<SetPreferredSupplierCommand>
{
    public async Task<Result> HandleAsync(SetPreferredSupplierCommand command, CancellationToken ct = default)
    {
        SupplierProduct? link = await db.SupplierProducts.FirstOrDefaultAsync(sp => sp.Id == command.Id, ct);
        if (link is null)
        {
            return Result.Failure(SupplierProductErrors.NotFound);
        }

        if (link.IsPreferred)
        {
            return Result.Success();
        }

        await db.SupplierProducts
            .Where(sp => sp.ProductId == link.ProductId && sp.IsPreferred)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsPreferred, false), ct);

        link.SetPreferred(true);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
