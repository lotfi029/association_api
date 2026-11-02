using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Hr.Contracts.Lookups;
using Hr.Domain;
using Hr.Infrastructure;
using SharedKernel;

namespace Hr.Application.Features.Lookups;

internal sealed class CreateJobTitleValidator : AbstractValidator<CreateJobTitleCommand>
{
    public CreateJobTitleValidator() => RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
}

/// <summary>Settings.Update.</summary>
internal sealed class CreateJobTitleHandler(HrDbContext db) : ICommandHandler<CreateJobTitleCommand, int>
{
    public async Task<Result<int>> HandleAsync(CreateJobTitleCommand command, CancellationToken ct = default)
    {
        Result<JobTitle> jobTitleResult = JobTitle.Create(command.NameAr).AddTo(db.JobTitles);
        if (jobTitleResult.IsFailure)
        {
            return jobTitleResult.Error;
        }

        JobTitle jobTitle = jobTitleResult.Value!;
        await db.SaveChangesAsync(ct);
        return Result.Success(jobTitle.Id);
    }
}
