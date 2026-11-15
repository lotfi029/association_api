using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Kitchen.Contracts.Masters;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Masters;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Masters;

/// <summary>KV2-K4 (BRD MD-1, K6): distribution destinations - an org-wide master (Kitchen.Destinations.*).</summary>
internal sealed class GetDestinationsHandler(KitchenDbContext db) : IQueryHandler<GetDestinationsQuery, IReadOnlyList<DestinationItem>>
{
    public async Task<Result<IReadOnlyList<DestinationItem>>> HandleAsync(GetDestinationsQuery query, CancellationToken ct = default)
    {
        string? pattern = LikePattern.Contains(query.Search);
        IQueryable<DistributionDestination> rows = db.DistributionDestinations.AsNoTracking().Where(d => query.IncludeInactive || d.IsActive);
        if (pattern is not null)
        {
            rows = rows.Where(d => EF.Functions.ILike(d.NameAr, pattern, LikePattern.EscapeChar));
        }

        if (EnumInput.TryParseDefined(query.Type, out DestinationType type))
        {
            rows = rows.Where(d => d.Type == type);
        }

        return await rows.OrderBy(d => d.NameAr).ThenBy(d => d.Id)
            .Select(d => new DestinationItem(d.Id, d.Type.ToString(), d.NameAr, d.Address, d.Contact, d.IsActive))
            .ToListAsync(ct);
    }
}

internal sealed class GetDestinationsValidator : AbstractValidator<GetDestinationsQuery>
{
    public GetDestinationsValidator() =>
        RuleFor(q => q.Type).Must(t => t is null || EnumInput.TryParseDefined(t, out DestinationType _)).WithMessage("نوع الجهة غير صالح.");
}

internal sealed class CreateDestinationValidator : AbstractValidator<CreateDestinationCommand>
{
    public CreateDestinationValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم الجهة مطلوب.").MaximumLength(200);
        RuleFor(c => c.Type).Must(t => EnumInput.TryParseDefined(t, out DestinationType _)).WithMessage("نوع الجهة غير صالح.");
        RuleFor(c => c.Address).MaximumLength(300);
        RuleFor(c => c.Contact).MaximumLength(150);
    }
}

internal sealed class CreateDestinationHandler(KitchenDbContext db) : ICommandHandler<CreateDestinationCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateDestinationCommand command, CancellationToken ct = default)
    {
        EnumInput.TryParseDefined(command.Type, out DestinationType type);
        Result<DistributionDestination> created = DistributionDestination.Create(type, command.NameAr, command.Address, command.Contact);
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.DistributionDestinations.Add(created.Value!);
        await db.SaveChangesAsync(ct);
        return created.Value!.Id;
    }
}

internal sealed class UpdateDestinationValidator : AbstractValidator<UpdateDestinationCommand>
{
    public UpdateDestinationValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم الجهة مطلوب.").MaximumLength(200);
        RuleFor(c => c.Type).Must(t => EnumInput.TryParseDefined(t, out DestinationType _)).WithMessage("نوع الجهة غير صالح.");
        RuleFor(c => c.Address).MaximumLength(300);
        RuleFor(c => c.Contact).MaximumLength(150);
    }
}

internal sealed class UpdateDestinationHandler(KitchenDbContext db) : ICommandHandler<UpdateDestinationCommand>
{
    public async Task<Result> HandleAsync(UpdateDestinationCommand command, CancellationToken ct = default)
    {
        DistributionDestination? destination = await db.DistributionDestinations.FirstOrDefaultAsync(d => d.Id == command.Id, ct);
        if (destination is null)
        {
            return DestinationErrors.NotFound;
        }

        EnumInput.TryParseDefined(command.Type, out DestinationType type);
        Result updated = destination.Update(type, command.NameAr, command.Address, command.Contact);
        if (updated.IsFailure)
        {
            return updated;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SetDestinationActiveHandler(KitchenDbContext db) : ICommandHandler<SetDestinationActiveCommand>
{
    public async Task<Result> HandleAsync(SetDestinationActiveCommand command, CancellationToken ct = default)
    {
        DistributionDestination? destination = await db.DistributionDestinations.FirstOrDefaultAsync(d => d.Id == command.Id, ct);
        if (destination is null)
        {
            return DestinationErrors.NotFound;
        }

        destination.SetActiveFlag(command.IsActive);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
