using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Reports;

internal sealed class GetMealDistributionReportValidator : AbstractValidator<GetMealDistributionReportQuery>
{
    public GetMealDistributionReportValidator()
    {
        this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
        this.ApplyDateRangeRules(q => q.FromDate, q => q.ToDate);
        RuleFor(q => q.Mode).Must(m => EnumInput.TryParseDefined<MealDistributionMode>(m, out _)).When(q => q.Mode is not null)
            .WithMessage("'Mode' must be a valid distribution mode.");
    }
}

/// <summary>Kitchen.Reports.View/.Export. Every line of a Confirmed distribution, filterable by
/// Mode and/or BeneficiaryId - the plan's own "by mode and by beneficiary" reads as filters on one
/// unified report, not two separate ones.</summary>
internal sealed class GetMealDistributionReportHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetMealDistributionReportQuery, MealDistributionReportPage>
{
    public async Task<Result<MealDistributionReportPage>> HandleAsync(GetMealDistributionReportQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Distributions.MealDistribution> distributions = db.MealDistributions.ApplyKitchenScope(kitchenContext)
            .Where(d => d.Status == DocumentStatus.Confirmed);

        if (query.KitchenId is { } kitchenId)
        {
            distributions = distributions.Where(d => d.KitchenId == kitchenId);
        }

        if (query.Mode is not null && EnumInput.TryParseDefined(query.Mode, out MealDistributionMode mode))
        {
            distributions = distributions.Where(d => d.Mode == mode);
        }

        if (query.FromDate is { } fromDate)
        {
            distributions = distributions.Where(d => d.Date >= fromDate);
        }

        if (query.ToDate is { } toDate)
        {
            distributions = distributions.Where(d => d.Date <= toDate);
        }

        IQueryable<Domain.Distributions.MealDistributionLine> lines = db.MealDistributionLines
            .Join(distributions, l => l.DistributionId, d => d.Id, (l, d) => new { Line = l, Distribution = d })
            .Where(x => query.BeneficiaryId == null || x.Line.BeneficiaryId == query.BeneficiaryId)
            .Select(x => x.Line);

        int totalCount = await lines.CountAsync(ct);

        List<Domain.Distributions.MealDistributionLine> pageLines = await lines
            .OrderBy(l => l.DistributionId).ThenBy(l => l.Id)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .ToListAsync(ct);

        Guid[] distributionIds = [.. pageLines.Select(l => l.DistributionId).Distinct()];
        Dictionary<Guid, (string Number, Guid KitchenId, DateOnly Date)> headers = await distributions
            .Where(d => distributionIds.Contains(d.Id))
            .Select(d => new { d.Id, d.Number, d.KitchenId, d.Date })
            .ToDictionaryAsync(d => d.Id, d => (d.Number, d.KitchenId, d.Date), ct);

        List<MealDistributionReportRow> items = [.. pageLines.Select(l =>
        {
            (string number, Guid kitchenId, DateOnly date) = headers[l.DistributionId];
            return new MealDistributionReportRow(l.DistributionId, number, kitchenId, date, l.Mode.ToString(), l.MealId, l.Qty, l.BeneficiaryId);
        })];

        return Result.Success(new MealDistributionReportPage(items, totalCount));
    }
}
