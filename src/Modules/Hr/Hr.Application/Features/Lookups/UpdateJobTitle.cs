using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Lookups;
using Hr.Domain;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using SharedKernel;

namespace Hr.Application.Features.Lookups;

internal sealed class UpdateJobTitleValidator : AbstractValidator<UpdateJobTitleCommand>
{
    public UpdateJobTitleValidator()
    {
        RuleFor(c => c.Id).GreaterThan(0);
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
    }
}

/// <summary>Settings.Update. BR-007: deactivation is a status flag (<see cref="JobTitle.Deactivate"/>),
/// never a row delete - bundled into this one command rather than a separate endpoint, matching
/// the deleted <c>LeaveType</c>'s own Update shape (H1) - LEAVE-2 removed that entity, this
/// comment kept the citation for the shape, not the type.</summary>
internal sealed class UpdateJobTitleHandler(HrDbContext db) : ICommandHandler<UpdateJobTitleCommand>
{
    public async Task<Result> HandleAsync(UpdateJobTitleCommand command, CancellationToken ct = default)
    {
        JobTitle? jobTitle = await db.JobTitles.FindAsync([command.Id], ct);
        if (jobTitle is null)
        {
            return Result.Failure(LookupErrors.JobTitleNotFound);
        }

        Result updateResult = jobTitle.Update(command.NameAr);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        if (command.IsActive)
        {
            jobTitle.Activate();
        }
        else
        {
            jobTitle.Deactivate();
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
