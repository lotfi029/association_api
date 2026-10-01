using BuildingBlocks.Messaging;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;
using Suppliers.Domain;
using Suppliers.Domain.Errors;
using Suppliers.Infrastructure;

namespace Suppliers.Application.Features;

internal sealed class SetPreferredSupplierValidator : AbstractValidator<SetPreferredSupplierCommand>
{
    public SetPreferredSupplierValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>
/// Inventory.SupplierProducts.SetPreferred. Clears any other preferred link for the same product
/// in the same (ambient - <c>DomainEventDispatchDecorator</c> already owns one per command)
/// transaction: the clearing save (RV2: tracked, so audited - was <c>ExecuteUpdateAsync</c>) runs first, strictly
/// before the later <c>SaveChangesAsync</c> that sets this row's own <c>IsPreferred</c>, so no two
/// rows are ever preferred at once and the partial unique index on
/// <c>SupplierProducts.ProductId</c> is never violated at any single-statement check. Not a
/// manually opened transaction - this handler already runs inside the decorator's own ambient
/// one; opening a second would throw.
/// </summary>
internal sealed class SetPreferredSupplierHandler(SuppliersDbContext db) : ICommandHandler<SetPreferredSupplierCommand>
{
    public async Task<Result> HandleAsync(SetPreferredSupplierCommand command, CancellationToken ct = default)
    {
        SupplierProduct? link = await db.SupplierProducts.FirstOrDefaultAsync(sp => sp.Id == command.Id, ct);
        if (link is null)
        {
            return Result.Failure(SupplierProductErrors.NotFound);
        }

        // RV3 (INV-F11): an unlinked link used to be accepted - it cleared the real preferred supplier and took the flag
        // itself, invisible behind the IsActive filter, so the product silently lost its preferred supplier.
        if (!link.IsActive)
        {
            return Result.Failure(SupplierProductErrors.Inactive);
        }

        if (link.IsPreferred)
        {
            return Result.Success();
        }

        // RV2 (X-M3): tracked loads, not ExecuteUpdateAsync - a set-based update bypasses the audit
        // interceptor, so "who made supplier X non-preferred" had no audit row. The clear is saved
        // first (its own statement), strictly before the save that sets this link, so the partial
        // unique index is never violated - the same ordering guarantee as before.
        List<SupplierProduct> previous = await db.SupplierProducts
            .Where(sp => sp.ProductId == link.ProductId && sp.IsPreferred)
            .ToListAsync(ct);
        foreach (SupplierProduct other in previous)
        {
            other.SetPreferred(false);
        }

        if (previous.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        link.SetPreferred(true);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
