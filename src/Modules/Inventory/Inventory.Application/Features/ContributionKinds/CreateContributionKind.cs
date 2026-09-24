using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.ContributionKinds;
using Inventory.Domain.Lookups;
using Inventory.Infrastructure;
using SharedKernel;

namespace Inventory.Application.Features.ContributionKinds;

internal sealed class CreateContributionKindValidator : AbstractValidator<CreateContributionKindCommand>
{
    public CreateContributionKindValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.NameEn).MaximumLength(150);
    }
}

/// <summary>Settings.Update. Plan §2.6: the data-driven Money/Goods boundary - a third kind (a
/// voucher, in-kind services) is one seeded row via this endpoint, not a code change.</summary>
internal sealed class CreateContributionKindHandler(InventoryDbContext db) : ICommandHandler<CreateContributionKindCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateContributionKindCommand command, CancellationToken ct = default)
    {
        var kind = ContributionKind.Create(command.NameAr, command.NameEn, command.RoutesToInventory);
        db.ContributionKinds.Add(kind);
        await db.SaveChangesAsync(ct);
        return Result.Success(kind.Id);
    }
}
