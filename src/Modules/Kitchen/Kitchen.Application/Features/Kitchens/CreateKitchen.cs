using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts.Kitchens;
using Kitchen.Domain.Kitchens;
using Kitchen.Infrastructure;
using SharedKernel;

namespace Kitchen.Application.Features.Kitchens;

internal sealed class CreateKitchenValidator : AbstractValidator<CreateKitchenCommand>
{
    public CreateKitchenValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.Location).MaximumLength(300);
    }
}

/// <summary>Kitchen.Kitchens.Create. Org-wide administration, unscoped - matches
/// Inventory's own CreateWarehouseHandler precedent (K0 disagreement 6).</summary>
internal sealed class CreateKitchenHandler(KitchenDbContext db) : ICommandHandler<CreateKitchenCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateKitchenCommand command, CancellationToken ct = default)
    {
        Result<KitchenSite> kitchenResult = KitchenSite.Create(command.NameAr, command.Location);
        if (kitchenResult.IsFailure)
        {
            return kitchenResult.Error;
        }

        KitchenSite kitchen = kitchenResult.Value!;

        db.Kitchens.Add(kitchen);
        await db.SaveChangesAsync(ct);
        return Result.Success(kitchen.Id);
    }
}
