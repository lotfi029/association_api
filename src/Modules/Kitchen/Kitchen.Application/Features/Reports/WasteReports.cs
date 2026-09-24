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

internal sealed class GetMaterialWasteReportValidator : AbstractValidator<GetMaterialWasteReportQuery>
{
    public GetMaterialWasteReportValidator()
    {
        this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
        this.ApplyDateRangeRules(q => q.FromDate, q => q.ToDate);
    }
}

/// <summary>Kitchen.Reports.View/.Export. Every line of a Confirmed material write-off.</summary>
internal sealed class GetMaterialWasteReportHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetMaterialWasteReportQuery, MaterialWasteReportPage>
{
    public async Task<Result<MaterialWasteReportPage>> HandleAsync(GetMaterialWasteReportQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.WriteOffs.MaterialWriteOff> writeOffs = db.MaterialWriteOffs.ApplyKitchenScope(kitchenContext)
            .Where(w => w.Status == DocumentStatus.Confirmed);

        if (query.KitchenId is { } kitchenId)
        {
            writeOffs = writeOffs.Where(w => w.KitchenId == kitchenId);
        }

        if (query.FromDate is { } fromDate)
        {
            writeOffs = writeOffs.Where(w => w.CreatedAtUtc >= fromDate.ToDateTime(TimeOnly.MinValue));
        }

        if (query.ToDate is { } toDate)
        {
            writeOffs = writeOffs.Where(w => w.CreatedAtUtc < toDate.AddDays(1).ToDateTime(TimeOnly.MinValue));
        }

        // H17/N9/INV-FIX-4's own caution: ordering an IQueryable<TCustomRecord> projected via
        // Join().Select(new Row(...)) fails to translate. Materialize the raw joined rows first,
        // then order/page in memory.
        List<MaterialWasteReportRow> rows = await db.MaterialWriteOffLines
            .Join(writeOffs, l => l.WriteOffId, w => w.Id, (l, w) => new { Line = l, WriteOff = w })
            .Select(x => new MaterialWasteReportRow(
                x.WriteOff.Id, x.WriteOff.Number, x.WriteOff.KitchenId, x.Line.ProductId, x.Line.SourceBatchId, x.Line.Quantity, x.WriteOff.Reason.ToString()))
            .ToListAsync(ct);

        List<MaterialWasteReportRow> ordered = [.. rows.OrderByDescending(r => r.Number)];
        int totalCount = ordered.Count;
        List<MaterialWasteReportRow> items = [.. ordered.Skip(query.Page * query.PageSize).Take(query.PageSize)];

        return Result.Success(new MaterialWasteReportPage(items, totalCount));
    }
}

internal sealed class GetMealWasteReportValidator : AbstractValidator<GetMealWasteReportQuery>
{
    public GetMealWasteReportValidator()
    {
        this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
        this.ApplyDateRangeRules(q => q.FromDate, q => q.ToDate);
    }
}

/// <summary>Kitchen.Reports.View/.Export. Every <c>MealWaste</c> row, manual and automatic alike
/// (<c>EmployeeId: null</c> for the automatic <c>MealExpiryWriteOffJob</c>, D-KIT-16).</summary>
internal sealed class GetMealWasteReportHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetMealWasteReportQuery, MealWasteReportPage>
{
    public async Task<Result<MealWasteReportPage>> HandleAsync(GetMealWasteReportQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Meals.MealWaste> waste = db.MealWaste.ApplyKitchenScope(kitchenContext);

        if (query.KitchenId is { } kitchenId)
        {
            waste = waste.Where(w => w.KitchenId == kitchenId);
        }

        if (query.FromDate is { } fromDate)
        {
            waste = waste.Where(w => w.CreatedAtUtc >= fromDate.ToDateTime(TimeOnly.MinValue));
        }

        if (query.ToDate is { } toDate)
        {
            waste = waste.Where(w => w.CreatedAtUtc < toDate.AddDays(1).ToDateTime(TimeOnly.MinValue));
        }

        int totalCount = await waste.CountAsync(ct);

        List<MealWasteReportRow> items = await waste
            .OrderByDescending(w => w.Number)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(w => new MealWasteReportRow(w.Id, w.Number, w.KitchenId, w.MealBatchId, w.Quantity, w.Reason.ToString(), w.EmployeeId))
            .ToListAsync(ct);

        return Result.Success(new MealWasteReportPage(items, totalCount));
    }
}
