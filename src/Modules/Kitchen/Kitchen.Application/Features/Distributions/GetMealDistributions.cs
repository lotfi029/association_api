using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Distributions;
using Kitchen.Domain.Distributions;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Distributions;

internal sealed class GetMealDistributionsValidator : AbstractValidator<GetMealDistributionsQuery>
{
    public GetMealDistributionsValidator() =>
        RuleFor(q => q.Status).Must(s => EnumInput.TryParseDefined<DocumentStatus>(s, out _)).When(q => q.Status is not null)
            .WithMessage("'Status' must be a valid document status.");
}

internal sealed class GetMealDistributionsHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetMealDistributionsQuery, IReadOnlyList<MealDistributionSummary>>
{
    public async Task<Result<IReadOnlyList<MealDistributionSummary>>> HandleAsync(GetMealDistributionsQuery query, CancellationToken ct = default)
    {
        IQueryable<MealDistribution> distributions = db.MealDistributions.ApplyKitchenScope(kitchenContext);

        if (query.KitchenId is { } kitchenId)
        {
            distributions = distributions.Where(d => d.KitchenId == kitchenId);
        }

        if (query.Status is not null && EnumInput.TryParseDefined(query.Status, out DocumentStatus status))
        {
            distributions = distributions.Where(d => d.Status == status);
        }

        List<MealDistributionSummary> summaries = await distributions
            .OrderByDescending(d => d.Number).ThenBy(d => d.Id)
            .Select(d => new MealDistributionSummary(d.Id, d.Number, d.KitchenId, d.Date, d.Mode.ToString(), d.Status.ToString()))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<MealDistributionSummary>>(summaries);
    }
}

internal sealed class GetMealDistributionHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetMealDistributionQuery, MealDistributionDetail>
{
    public async Task<Result<MealDistributionDetail>> HandleAsync(GetMealDistributionQuery query, CancellationToken ct = default)
    {
        MealDistribution? distribution = await db.MealDistributions.FirstOrDefaultAsync(d => d.Id == query.Id, ct);
        if (distribution is null)
        {
            return Result.Failure<MealDistributionDetail>(MealDistributionErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, kitchenContext, distribution.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<MealDistributionDetail>(scope.Error);
        }

        List<MealDistributionLineDetail> lines = await db.MealDistributionLines
            .Where(l => l.DistributionId == distribution.Id)
            .Select(l => new MealDistributionLineDetail(l.Id, l.MealId, l.Qty, l.BeneficiaryId))
            .ToListAsync(ct);

        return Result.Success(new MealDistributionDetail(
            distribution.Id, distribution.Number, distribution.KitchenId, distribution.Date, distribution.Mode.ToString(),
            distribution.RecipientNote, distribution.Status.ToString(), lines));
    }
}

/// <summary>B1.2-6. Mirrors <see cref="GetMealDistributionHandler"/>'s own scope-guard call exactly -
/// <c>MealDistribution</c> is an AMS0002-watched type, and this handler's own <c>db.MealDistributions</c>
/// read needs a reachable scope-gate call in the same method; <c>MealDistributionLine</c>/
/// <c>MealDistributionAllocation</c> are not watched.</summary>
internal sealed class GetMealDistributionAllocationsHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetMealDistributionAllocationsQuery, IReadOnlyList<MealDistributionAllocationItem>>
{
    public async Task<Result<IReadOnlyList<MealDistributionAllocationItem>>> HandleAsync(
        GetMealDistributionAllocationsQuery query, CancellationToken ct = default)
    {
        MealDistribution? distribution = await db.MealDistributions.FirstOrDefaultAsync(d => d.Id == query.DistributionId, ct);
        if (distribution is null)
        {
            return Result.Failure<IReadOnlyList<MealDistributionAllocationItem>>(MealDistributionErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, kitchenContext, distribution.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<IReadOnlyList<MealDistributionAllocationItem>>(scope.Error);
        }

        List<MealDistributionAllocationItem> items = await db.MealDistributionLines
            .Where(l => l.DistributionId == distribution.Id)
            .Join(db.MealDistributionAllocations, l => l.Id, a => a.LineId,
                (l, a) => new MealDistributionAllocationItem(a.LineId, a.MealBatchId, null, a.Qty))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<MealDistributionAllocationItem>>(items);
    }
}
