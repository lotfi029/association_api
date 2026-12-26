using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks.Messaging;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

internal sealed class CreateEducationStatusValidator : AbstractValidator<CreateEducationStatusCommand>
{
    public CreateEducationStatusValidator() => RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
}

/// <summary>Beneficiaries.Settings.Manage. FAM-A2 (plan §2.3): seeded by FamiliesV1; a further value is one row through this endpoint.
/// Deactivated, never deleted.</summary>
internal sealed class CreateEducationStatusHandler(BeneficiariesDbContext db) : ICommandHandler<CreateEducationStatusCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateEducationStatusCommand command, CancellationToken ct = default)
    {
        Result<EducationStatus> statusResult = EducationStatus.Create(command.NameAr);
        if (statusResult.IsFailure)
        {
            return statusResult.Error;
        }

        EducationStatus status = statusResult.Value!;
        db.EducationStatuses.Add(status);
        await db.SaveChangesAsync(ct);
        return Result.Success(status.Id);
    }
}

internal sealed class UpdateEducationStatusValidator : AbstractValidator<UpdateEducationStatusCommand>
{
    public UpdateEducationStatusValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
    }
}

internal sealed class UpdateEducationStatusHandler(BeneficiariesDbContext db) : ICommandHandler<UpdateEducationStatusCommand>
{
    public async Task<Result> HandleAsync(UpdateEducationStatusCommand command, CancellationToken ct = default)
    {
        EducationStatus? status = await db.EducationStatuses.FirstOrDefaultAsync(s => s.Id == command.Id, ct);
        if (status is null)
        {
            return Result.Failure(LookupErrors.EducationStatusNotFound);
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

internal sealed class GetEducationStatusesHandler(BeneficiariesDbContext db) : IQueryHandler<GetEducationStatusesQuery, IReadOnlyList<EducationStatusSummary>>
{
    public async Task<Result<IReadOnlyList<EducationStatusSummary>>> HandleAsync(GetEducationStatusesQuery query, CancellationToken ct = default)
    {
        IQueryable<EducationStatus> statuses = db.EducationStatuses;
        if (!query.IncludeInactive)
        {
            statuses = statuses.Where(s => s.IsActive);
        }

        List<EducationStatusSummary> summaries = await statuses
            .OrderBy(s => s.NameAr).ThenBy(s => s.Id)
            .Select(s => new EducationStatusSummary(s.Id, s.NameAr, s.IsActive))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<EducationStatusSummary>>(summaries);
    }
}
