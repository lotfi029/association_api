using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks.Messaging;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

internal sealed class CreateIncomeStatusValidator : AbstractValidator<CreateIncomeStatusCommand>
{
    public CreateIncomeStatusValidator() => RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
}

/// <summary>Beneficiaries.Settings.Manage. FAM-A2 (plan §2.3): seeded by FamiliesV1; a further value is one row through this endpoint.
/// Deactivated, never deleted.</summary>
internal sealed class CreateIncomeStatusHandler(BeneficiariesDbContext db) : ICommandHandler<CreateIncomeStatusCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateIncomeStatusCommand command, CancellationToken ct = default)
    {
        Result<IncomeStatus> statusResult = IncomeStatus.Create(command.NameAr);
        if (statusResult.IsFailure)
        {
            return statusResult.Error;
        }

        IncomeStatus status = statusResult.Value!;
        db.IncomeStatuses.Add(status);
        await db.SaveChangesAsync(ct);
        return Result.Success(status.Id);
    }
}

internal sealed class UpdateIncomeStatusValidator : AbstractValidator<UpdateIncomeStatusCommand>
{
    public UpdateIncomeStatusValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
    }
}

internal sealed class UpdateIncomeStatusHandler(BeneficiariesDbContext db) : ICommandHandler<UpdateIncomeStatusCommand>
{
    public async Task<Result> HandleAsync(UpdateIncomeStatusCommand command, CancellationToken ct = default)
    {
        IncomeStatus? status = await db.IncomeStatuses.FirstOrDefaultAsync(s => s.Id == command.Id, ct);
        if (status is null)
        {
            return Result.Failure(LookupErrors.IncomeStatusNotFound);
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

internal sealed class GetIncomeStatusesHandler(BeneficiariesDbContext db) : IQueryHandler<GetIncomeStatusesQuery, IReadOnlyList<IncomeStatusSummary>>
{
    public async Task<Result<IReadOnlyList<IncomeStatusSummary>>> HandleAsync(GetIncomeStatusesQuery query, CancellationToken ct = default)
    {
        IQueryable<IncomeStatus> statuses = db.IncomeStatuses;
        if (!query.IncludeInactive)
        {
            statuses = statuses.Where(s => s.IsActive);
        }

        List<IncomeStatusSummary> summaries = await statuses
            .OrderBy(s => s.NameAr).ThenBy(s => s.Id)
            .Select(s => new IncomeStatusSummary(s.Id, s.NameAr, s.IsActive))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<IncomeStatusSummary>>(summaries);
    }
}
