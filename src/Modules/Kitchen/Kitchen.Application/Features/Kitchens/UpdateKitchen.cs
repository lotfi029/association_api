using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts.Kitchens;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Kitchens;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Kitchens;

internal sealed class UpdateKitchenValidator : AbstractValidator<UpdateKitchenCommand>
{
    public UpdateKitchenValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.Location).MaximumLength(300);
    }
}

/// <summary>Kitchen.Kitchens.Update. Org-wide administration, unscoped - same reasoning as
/// <see cref="CreateKitchenHandler"/>.</summary>
internal sealed class UpdateKitchenHandler(KitchenDbContext db) : ICommandHandler<UpdateKitchenCommand>
{
    public async Task<Result> HandleAsync(UpdateKitchenCommand command, CancellationToken ct = default)
    {
        KitchenSite? kitchen = await db.Kitchens.FirstOrDefaultAsync(k => k.Id == command.Id, ct);
        if (kitchen is null)
        {
            return Result.Failure(KitchenErrors.NotFound);
        }

        Result updateResult = kitchen.Update(command.NameAr, command.Location);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }


        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
