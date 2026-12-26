using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks.Messaging;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

internal sealed class CreateWorkStatusValidator : AbstractValidator<CreateWorkStatusCommand>
{
    public CreateWorkStatusValidator() => RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
}

/// <summary>Beneficiaries.Settings.Manage. FAM-A2 (plan §2.3): seeded by FamiliesV1; a further value is one row through this endpoint.
/// Deactivated, never deleted.</summary>
internal sealed class CreateWorkStatusHandler(BeneficiariesDbContext db) : ICommandHandler<CreateWorkStatusCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateWorkStatusCommand command, CancellationToken ct = default)
    {
        Result<WorkStatus> statusResult = WorkStatus.Create(command.NameAr);
        if (statusResult.IsFailure)
        {
            return statusResult.Error;
        }

        WorkStatus status = statusResult.Value!;
        db.WorkStatuses.Add(status);
        await db.SaveChangesAsync(ct);
        return Result.Success(status.Id);
    }
}

internal sealed class UpdateWorkStatusValidator : AbstractValidator<UpdateWorkStatusCommand>
{
    public UpdateWorkStatusValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
    }
}

internal sealed class UpdateWorkStatusHandler(BeneficiariesDbContext db) : ICommandHandler<UpdateWorkStatusCommand>
{
    public async Task<Result> HandleAsync(UpdateWorkStatusCommand command, CancellationToken ct = default)
    {
        WorkStatus? status = await db.WorkStatuses.FirstOrDefaultAsync(s => s.Id == command.Id, ct);
        if (status is null)
        {
            return Result.Failure(LookupErrors.WorkStatusNotFound);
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

internal sealed class GetWorkStatusesHandler(BeneficiariesDbContext db) : IQueryHandler<GetWorkStatusesQuery, IReadOnlyList<WorkStatusSummary>>
{
    public async Task<Result<IReadOnlyList<WorkStatusSummary>>> HandleAsync(GetWorkStatusesQuery query, CancellationToken ct = default)
    {
        IQueryable<WorkStatus> statuses = db.WorkStatuses;
        if (!query.IncludeInactive)
        {
            statuses = statuses.Where(s => s.IsActive);
        }

        List<WorkStatusSummary> summaries = await statuses
            .OrderBy(s => s.NameAr).ThenBy(s => s.Id)
            .Select(s => new WorkStatusSummary(s.Id, s.NameAr, s.IsActive))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<WorkStatusSummary>>(summaries);
    }
}
