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
        RuleFor(c => c.NameEn).MaximumLength(150);
        RuleFor(c => c.Location).MaximumLength(300);
    }
}

/// <summary>Kitchen.Kitchens.Create. Org-wide administration, unscoped - matches
/// Inventory's own CreateWarehouseHandler precedent (K0 disagreement 6).</summary>
internal sealed class CreateKitchenHandler(KitchenDbContext db) : ICommandHandler<CreateKitchenCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateKitchenCommand command, CancellationToken ct = default)
    {
        var kitchen = KitchenSite.Create(command.NameAr, command.NameEn, command.Location);

        db.Kitchens.Add(kitchen);
        await db.SaveChangesAsync(ct);
        return Result.Success(kitchen.Id);
    }
}
