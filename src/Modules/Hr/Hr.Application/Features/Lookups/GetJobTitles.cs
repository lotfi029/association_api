using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Lookups;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.Lookups;

/// <summary>Settings.View. No validator - a parameterless query.</summary>
internal sealed class GetJobTitlesHandler(HrDbContext db) : IQueryHandler<GetJobTitlesQuery, IReadOnlyList<JobTitleSummary>>
{
    public async Task<Result<IReadOnlyList<JobTitleSummary>>> HandleAsync(GetJobTitlesQuery query, CancellationToken ct = default)
    {
        List<JobTitleSummary> jobTitles = await db.JobTitles
            .OrderBy(j => j.NameAr)
            .Select(j => new JobTitleSummary(j.Id, j.NameAr, j.NameEn, j.IsActive))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<JobTitleSummary>>(jobTitles);
    }
}

internal sealed class GetJobTitleValidator : AbstractValidator<GetJobTitleQuery>
{
    public GetJobTitleValidator() => RuleFor(q => q.Id).GreaterThan(0);
}

/// <summary>Settings.View.</summary>
internal sealed class GetJobTitleHandler(HrDbContext db) : IQueryHandler<GetJobTitleQuery, JobTitleSummary>
{
    public async Task<Result<JobTitleSummary>> HandleAsync(GetJobTitleQuery query, CancellationToken ct = default)
    {
        JobTitleSummary? jobTitle = await db.JobTitles
            .Where(j => j.Id == query.Id)
            .Select(j => new JobTitleSummary(j.Id, j.NameAr, j.NameEn, j.IsActive))
            .FirstOrDefaultAsync(ct);

        return jobTitle is null
            ? Result.Failure<JobTitleSummary>(LookupErrors.JobTitleNotFound)
            : Result.Success(jobTitle);
    }
}
