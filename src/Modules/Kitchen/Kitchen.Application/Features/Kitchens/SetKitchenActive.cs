using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts.Kitchens;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Kitchens;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Kitchens;

internal sealed class SetKitchenActiveValidator : AbstractValidator<SetKitchenActiveCommand>
{
    public SetKitchenActiveValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.Kitchens.ChangeStatus. Org-wide administration, unscoped - same reasoning as
/// <see cref="CreateKitchenHandler"/>.</summary>
internal sealed class SetKitchenActiveHandler(KitchenDbContext db) : ICommandHandler<SetKitchenActiveCommand>
{
    public async Task<Result> HandleAsync(SetKitchenActiveCommand command, CancellationToken ct = default)
    {
        KitchenSite? kitchen = await db.Kitchens.FirstOrDefaultAsync(k => k.Id == command.Id, ct);
        if (kitchen is null)
        {
            return Result.Failure(KitchenErrors.NotFound);
        }

        if (command.IsActive)
        {
            kitchen.Activate();
        }
        else
        {
            kitchen.Deactivate();
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
