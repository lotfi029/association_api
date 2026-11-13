using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.ContributionKinds;
using Inventory.Domain.Errors;
using Inventory.Domain.Lookups;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.ContributionKinds;

internal sealed class UpdateContributionKindValidator : AbstractValidator<UpdateContributionKindCommand>
{
    public UpdateContributionKindValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
    }
}

/// <summary>Settings.Update. <c>RoutesToInventory</c> is deliberately not editable here - it is
/// fixed at creation (no setter on the entity). Changing the routing boundary for a kind that
/// existing receipts already reference under its original semantics would retroactively
/// reinterpret history; a genuinely new routing behavior is a new seeded row, matching plan
/// §2.6's own "one seeded row, not a code change" framing.</summary>
internal sealed class UpdateContributionKindHandler(InventoryDbContext db) : ICommandHandler<UpdateContributionKindCommand>
{
    public async Task<Result> HandleAsync(UpdateContributionKindCommand command, CancellationToken ct = default)
    {
        ContributionKind? kind = await db.ContributionKinds.FirstOrDefaultAsync(k => k.Id == command.Id, ct);
        if (kind is null)
        {
            return Result.Failure(ContributionKindErrors.NotFound);
        }

        Result renamed = kind.Rename(command.NameAr); // RVF: the name was validated and then dropped (N3 OPEN row)
        if (renamed.IsFailure)
        {
            return renamed;
        }

        if (command.IsActive)
        {
            kind.Activate();
        }
        else
        {
            if (kind.IsActive && kind.RoutesToInventory
                && !await db.ContributionKinds.AnyAsync(k => k.Id != kind.Id && k.IsActive && k.RoutesToInventory, ct))
            {
                return Result.Failure(ContributionKindErrors.LastRouting);
            }

            kind.Deactivate();
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
