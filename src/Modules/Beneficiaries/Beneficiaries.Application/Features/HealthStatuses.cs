using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks.Messaging;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

internal sealed class CreateHealthStatusValidator : AbstractValidator<CreateHealthStatusCommand>
{
    public CreateHealthStatusValidator() => RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
}

/// <summary>Beneficiaries.Settings.Manage. FAM-A2 (plan §2.3): seeded by FamiliesV1; a further value is one row through this endpoint.
/// Deactivated, never deleted.</summary>
internal sealed class CreateHealthStatusHandler(BeneficiariesDbContext db) : ICommandHandler<CreateHealthStatusCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateHealthStatusCommand command, CancellationToken ct = default)
    {
        Result<HealthStatus> statusResult = HealthStatus.Create(command.NameAr);
        if (statusResult.IsFailure)
        {
            return statusResult.Error;
        }

        HealthStatus status = statusResult.Value!;
        db.HealthStatuses.Add(status);
        await db.SaveChangesAsync(ct);
        return Result.Success(status.Id);
    }
}

internal sealed class UpdateHealthStatusValidator : AbstractValidator<UpdateHealthStatusCommand>
{
    public UpdateHealthStatusValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
    }
}

internal sealed class UpdateHealthStatusHandler(BeneficiariesDbContext db) : ICommandHandler<UpdateHealthStatusCommand>
{
    public async Task<Result> HandleAsync(UpdateHealthStatusCommand command, CancellationToken ct = default)
    {
        HealthStatus? status = await db.HealthStatuses.FirstOrDefaultAsync(s => s.Id == command.Id, ct);
        if (status is null)
        {
            return Result.Failure(LookupErrors.HealthStatusNotFound);
        }

        Result updated = status.Update(command.NameAr);
        if (updated.IsFailure)
        {
            return updated.Error;
        }


        if (command.IsActive)
        {
            status.Activate();
        }
        else
        {
            status.Deactivate();
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class GetHealthStatusesHandler(BeneficiariesDbContext db) : IQueryHandler<GetHealthStatusesQuery, IReadOnlyList<HealthStatusSummary>>
{
    public async Task<Result<IReadOnlyList<HealthStatusSummary>>> HandleAsync(GetHealthStatusesQuery query, CancellationToken ct = default)
    {
        IQueryable<HealthStatus> statuses = db.HealthStatuses;
        if (!query.IncludeInactive)
        {
            statuses = statuses.Where(s => s.IsActive);
        }

        List<HealthStatusSummary> summaries = await statuses
            .OrderBy(s => s.NameAr).ThenBy(s => s.Id)
            .Select(s => new HealthStatusSummary(s.Id, s.NameAr, s.IsActive))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<HealthStatusSummary>>(summaries);
    }
}
