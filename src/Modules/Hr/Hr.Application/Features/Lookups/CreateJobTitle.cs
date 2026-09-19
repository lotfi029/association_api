using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Lookups;
using Hr.Domain;
using Hr.Infrastructure;
using SharedKernel;

namespace Hr.Application.Features.Lookups;

internal sealed class CreateJobTitleValidator : AbstractValidator<CreateJobTitleCommand>
{
    public CreateJobTitleValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.NameEn).MaximumLength(150);
    }
}

/// <summary>Settings.Update.</summary>
internal sealed class CreateJobTitleHandler(HrDbContext db) : ICommandHandler<CreateJobTitleCommand, int>
{
    public async Task<Result<int>> HandleAsync(CreateJobTitleCommand command, CancellationToken ct = default)
    {
        var jobTitle = JobTitle.Create(command.NameAr, command.NameEn);
        db.JobTitles.Add(jobTitle);
        await db.SaveChangesAsync(ct);
        return Result.Success(jobTitle.Id);
    }
}
