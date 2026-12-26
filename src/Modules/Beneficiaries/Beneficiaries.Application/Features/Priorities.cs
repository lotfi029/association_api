using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks.Messaging;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

/// <summary>BS-A2 (change #7): the shared input rules of a priority - an Arabic name (≤ 150), a rank 1..1000, a design-token
/// name (≤ 32, letters/digits/dash).</summary>
internal static class PriorityInput
{
    public static void Rules<T>(
        AbstractValidator<T> v, System.Linq.Expressions.Expression<Func<T, string>> nameAr, System.Linq.Expressions.Expression<Func<T, int>> rank,
        System.Linq.Expressions.Expression<Func<T, string>> colorToken)
    {
        v.RuleFor(nameAr).NotEmpty().MaximumLength(150);
        v.RuleFor(rank).InclusiveBetween(1, 1000).WithMessage("الترتيب من 1 إلى 1000.");
        v.RuleFor(colorToken).NotEmpty().MaximumLength(BeneficiaryPriority.MaxColorTokenLength)
            .Matches("^[A-Za-z0-9-]+$").WithMessage("رمز اللون حروف لاتينية وأرقام وشرطة فقط.");
    }
}

internal sealed class CreatePriorityValidator : AbstractValidator<CreatePriorityCommand>
{
    public CreatePriorityValidator() => PriorityInput.Rules(this, c => c.NameAr, c => c.Rank, c => c.ColorToken);
}

/// <summary>Beneficiaries.Settings.Manage. A rank already used by another priority (active or not) → 409 <c>Priority.RankTaken</c>
/// (the unique index backs it).</summary>
internal sealed class CreatePriorityHandler(BeneficiariesDbContext db) : ICommandHandler<CreatePriorityCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreatePriorityCommand command, CancellationToken ct = default)
    {
        if (await db.BeneficiaryPriorities.AnyAsync(p => p.Rank == command.Rank, ct))
        {
            return Result.Failure<Guid>(LookupErrors.PriorityRankTaken);
        }

        Result<BeneficiaryPriority> priorityResult = BeneficiaryPriority.Create(command.NameAr.Trim(), command.Rank, command.ColorToken.Trim());
        if (priorityResult.IsFailure)
        {
            return priorityResult.Error;
        }

        BeneficiaryPriority priority = priorityResult.Value!;
        db.BeneficiaryPriorities.Add(priority);
        await db.SaveChangesAsync(ct);
        return Result.Success(priority.Id);
    }
}

internal sealed class UpdatePriorityValidator : AbstractValidator<UpdatePriorityCommand>
{
    public UpdatePriorityValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        PriorityInput.Rules(this, c => c.NameAr, c => c.Rank, c => c.ColorToken);
    }
}

/// <summary>Beneficiaries.Settings.Manage. Rename, re-rank, re-colour, deactivate or reactivate - never delete (BR-007). A deactivated
/// priority stays on the beneficiaries that hold it; it is only refused as a NEW choice.</summary>
internal sealed class UpdatePriorityHandler(BeneficiariesDbContext db) : ICommandHandler<UpdatePriorityCommand>
{
    public async Task<Result> HandleAsync(UpdatePriorityCommand command, CancellationToken ct = default)
    {
        BeneficiaryPriority? priority = await db.BeneficiaryPriorities.FirstOrDefaultAsync(p => p.Id == command.Id, ct);
        if (priority is null)
        {
            return Result.Failure(LookupErrors.PriorityNotFound);
        }

        if (await db.BeneficiaryPriorities.AnyAsync(p => p.Rank == command.Rank && p.Id != command.Id, ct))
        {
            return Result.Failure(LookupErrors.PriorityRankTaken);
        }

        Result updated = priority.Update(command.NameAr.Trim(), command.Rank, command.ColorToken.Trim());
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        if (command.IsActive)
        {
            priority.Activate();
        }
        else
        {
            priority.Deactivate();
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class GetPrioritiesHandler(BeneficiariesDbContext db) : IQueryHandler<GetPrioritiesQuery, IReadOnlyList<PrioritySummary>>
{
    public async Task<Result<IReadOnlyList<PrioritySummary>>> HandleAsync(GetPrioritiesQuery query, CancellationToken ct = default)
    {
        IQueryable<BeneficiaryPriority> priorities = db.BeneficiaryPriorities;
        if (!query.IncludeInactive)
        {
            priorities = priorities.Where(p => p.IsActive);
        }

        List<PrioritySummary> items = await priorities
            .OrderBy(p => p.Rank)
            .Select(p => new PrioritySummary(p.Id, p.NameAr, p.Rank, p.ColorToken, p.IsActive))
            .ToListAsync(ct);
        return Result.Success<IReadOnlyList<PrioritySummary>>(items);
    }
}
