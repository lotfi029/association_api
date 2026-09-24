using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Domain.WriteOffs;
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

        // KFIX-1/F3+F8: filter on the CONFIRMATION ledger row's own TransactionDate (Cairo local
        // midnight), not the header's CreatedAtUtc - a per-document EXISTS, never a join (a join
        // would multiply rows: one ledger row per LINE, not per document).
        if (query.FromDate is { } fromDate || query.ToDate is { } toDate)
        {
            DateTime? fromUtc = query.FromDate is { } fd ? OrganizationCalendar.LocalDayStartUtc(fd) : null;
            DateTime? toUtc = query.ToDate is { } td ? OrganizationCalendar.LocalDayStartUtc(td.AddDays(1)) : null;
            writeOffs = writeOffs.Where(w => db.KitchenStockTransactions.Any(t =>
                t.SourceDocumentType == nameof(MaterialWriteOff) && t.SourceDocumentId == w.Id
                && (fromUtc == null || t.TransactionDate >= fromUtc)
                && (toUtc == null || t.TransactionDate < toUtc)));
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

        // KFIX-1/F3: Cairo local midnight, not naive UTC midnight. Stays on CreatedAtUtc (not F8) -
        // meal waste is confirmed the instant it's created, so CreatedAtUtc is already the right column.
        if (query.FromDate is { } fromDate)
        {
            waste = waste.Where(w => w.CreatedAtUtc >= OrganizationCalendar.LocalDayStartUtc(fromDate));
        }

        if (query.ToDate is { } toDate)
        {
            waste = waste.Where(w => w.CreatedAtUtc < OrganizationCalendar.LocalDayStartUtc(toDate.AddDays(1)));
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
