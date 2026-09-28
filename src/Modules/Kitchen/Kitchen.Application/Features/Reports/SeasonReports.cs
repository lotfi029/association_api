using System.Text.Json;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Hr.Contracts;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Costing;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Seasons;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Reports;

/// <summary>SE-A3 (F9): writes and reads the frozen R2 report. One <c>Summary</c> row (the whole report) and one
/// <c>Sponsor</c> row per block, written once in the close transaction; web-default JSON (camelCase), the same
/// shape the endpoint returns live.</summary>
internal static class SeasonReportFreezer
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void Write(KitchenDbContext db, SeasonReport live, DateTime nowUtc)
    {
        SeasonReport frozen = live with { IsFrozen = true, FrozenAtUtc = nowUtc };
        db.SeasonReportSnapshots.Add(SeasonReportSnapshot.Write(
            frozen.Summary.SeasonId, SeasonReportSnapshot.SummarySection, null, JsonSerializer.Serialize(frozen, Json), nowUtc));
        foreach (SeasonSponsorBlock block in frozen.Sponsors)
        {
            db.SeasonReportSnapshots.Add(SeasonReportSnapshot.Write(
                frozen.Summary.SeasonId, SeasonReportSnapshot.SponsorSection, block.SupplierId, JsonSerializer.Serialize(block, Json), nowUtc));
        }
    }

    public static async Task<SeasonReport?> ReadAsync(KitchenDbContext db, Guid seasonId, CancellationToken ct)
    {
        string? payload = await db.SeasonReportSnapshots.AsNoTracking()
            .Where(s => s.SeasonId == seasonId && s.Section == SeasonReportSnapshot.SummarySection)
            .OrderByDescending(s => s.CreatedAtUtc)
            .Select(s => s.PayloadJson)
            .FirstOrDefaultAsync(ct);
        return payload is null ? null : JsonSerializer.Deserialize<SeasonReport>(payload, Json);
    }
}

/// <summary>
/// Kitchen.Reports.View + the kitchen scope (the season's). SE-A3 (R2): live while the season is not Closed; after
/// close the frozen snapshot (F9), unless <c>?live=true</c>, which only the administrator may ask for (checked as
/// <c>Kitchen.Kitchens.OperateAll</c>, the one seeded kitchen grant only Admin holds - <c>ICurrentUser</c> exposes no
/// roles). A season closed before snapshots existed (SE-A1, the backfill) has none and is computed live, marked
/// not frozen.
/// </summary>
internal sealed class GetSeasonReportHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IProductDirectory products, IBatchDirectory batches, IUnitCostEstimator estimator,
    ISupplierDirectory suppliers, ISeasonInventoryReader seasonInventory, IIngredientValueSource values, IEmployeeDirectory employees,
    ICurrentUser currentUser, TimeProvider timeProvider)
    : IQueryHandler<GetSeasonReportQuery, SeasonReport>
{
    public async Task<Result<SeasonReport>> HandleAsync(GetSeasonReportQuery query, CancellationToken ct = default)
    {
        Result<SeasonReport> report = await SeasonReportReads.LoadAsync(
            db, kitchenContext, products, batches, estimator, suppliers, seasonInventory, values, employees, currentUser, timeProvider, query.SeasonId, query.Live, ct);
        // FIX-2 (D2): redacted on read - the frozen snapshot itself is never changed.
        return report.IsFailure ? report : Result.Success(CostVisibility.For(currentUser).Apply(report.Value!));
    }
}

/// <summary>Kitchen.Reports.View. SE-A3 (R2): one sponsor's block and thank-you letter, from the same (frozen or live)
/// report; a supplier who isn't in it → 404 <c>Season.SponsorNotInReport</c>.</summary>
internal sealed class GetSeasonSponsorReportHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IProductDirectory products, IBatchDirectory batches, IUnitCostEstimator estimator,
    ISupplierDirectory suppliers, ISeasonInventoryReader seasonInventory, IIngredientValueSource values, IEmployeeDirectory employees,
    ICurrentUser currentUser, TimeProvider timeProvider)
    : IQueryHandler<GetSeasonSponsorReportQuery, SeasonSponsorReport>
{
    public async Task<Result<SeasonSponsorReport>> HandleAsync(GetSeasonSponsorReportQuery query, CancellationToken ct = default)
    {
        Result<SeasonReport> report = await SeasonReportReads.LoadAsync(
            db, kitchenContext, products, batches, estimator, suppliers, seasonInventory, values, employees, currentUser, timeProvider, query.SeasonId, query.Live, ct);
        if (report.IsFailure)
        {
            return Result.Failure<SeasonSponsorReport>(report.Error);
        }

        SeasonReport r = report.Value!;
        SeasonSponsorBlock? block = r.Sponsors.FirstOrDefault(s => s.SupplierId == query.SupplierId);
        return block is null
            ? Result.Failure<SeasonSponsorReport>(SeasonErrors.SponsorNotInReport)
            : Result.Success(new SeasonSponsorReport(r.IsFrozen, r.Summary.SeasonId, r.Summary.NameAr, r.Summary.KitchenNameAr, CostVisibility.For(currentUser).Apply(block)));
    }
}

internal static class SeasonReportReads
{
    public static async Task<Result<SeasonReport>> LoadAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, IProductDirectory products, IBatchDirectory batches, IUnitCostEstimator estimator,
        ISupplierDirectory suppliers, ISeasonInventoryReader seasonInventory, IIngredientValueSource values, IEmployeeDirectory employees,
        ICurrentUser currentUser, TimeProvider timeProvider, Guid seasonId, bool live, CancellationToken ct)
    {
        Season? season = await db.Seasons.ApplyKitchenScope(kitchenContext).AsNoTracking().FirstOrDefaultAsync(s => s.Id == seasonId, ct);
        if (season is null)
        {
            return Result.Failure<SeasonReport>(SeasonErrors.NotFound);
        }

        if (season.Status == SeasonStatus.Closed)
        {
            if (live)
            {
                if (!currentUser.HasPermission(KitchenPermissions.Kitchens.OperateAll))
                {
                    return Result.Failure<SeasonReport>(ReportErrors.LiveNotPermitted);
                }
            }
            else if (await SeasonReportFreezer.ReadAsync(db, seasonId, ct) is { } frozen)
            {
                return Result.Success(frozen);
            }
        }

        var builder = new SeasonReportBuilder(db, kitchenContext, products, batches, estimator, suppliers, seasonInventory, values, employees, timeProvider);
        return await builder.BuildAsync(seasonId, ct) is { } report
            ? Result.Success(report)
            : Result.Failure<SeasonReport>(SeasonErrors.NotFound);
    }
}
