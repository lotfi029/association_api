using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Reports;
using Inventory.Domain.Beneficiaries;
using Inventory.Domain.Distribution;
using Inventory.Domain.Enums;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Reports;

/// <summary>INV-FIX-4/H1: paging and a sane date range - none of this file's four report queries
/// had a validator before this session.</summary>
internal sealed class GetDistributionReportValidator : AbstractValidator<GetDistributionReportQuery>
{
    public GetDistributionReportValidator()
    {
        this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
        this.ApplyDateRangeRules(q => q.FromDate, q => q.ToDate);
    }
}

internal sealed class GetNeedsFulfilmentReportValidator : AbstractValidator<GetNeedsFulfilmentReportQuery>
{
    public GetNeedsFulfilmentReportValidator()
    {
        this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
        RuleFor(q => q.EvaluatedAt).Must(d => d is not { Year: > BuildingBlocks.Validation.DateRangeRules.MaxYear }).When(q => q.EvaluatedAt is not null)
            .WithMessage($"'Evaluated At' must not be after year {BuildingBlocks.Validation.DateRangeRules.MaxYear}.");
    }
}

internal sealed class GetBeneficiaryAssistanceReportValidator : AbstractValidator<GetBeneficiaryAssistanceReportQuery>
{
    public GetBeneficiaryAssistanceReportValidator()
    {
        RuleFor(q => q.BeneficiaryId).NotEmpty();
        this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
        this.ApplyDateRangeRules(q => q.FromDate, q => q.ToDate);
    }
}

internal sealed class GetAidValueReportValidator : AbstractValidator<GetAidValueReportQuery>
{
    public GetAidValueReportValidator()
    {
        this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
        this.ApplyDateRangeRules(q => q.FromDate, q => q.ToDate);
    }
}

/// <summary>FR-RPT-006. Confirmed distributions only, one row per line.</summary>
internal sealed class GetDistributionReportHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetDistributionReportQuery, DistributionReportListPage>
{
    public async Task<Result<DistributionReportListPage>> HandleAsync(GetDistributionReportQuery query, CancellationToken ct = default)
    {
        // INV-FIX-2/M1: SupplierId is NOT applied at the document level here (unlike the list
        // endpoints, where "does any line match" is the right question) - this report returns
        // one row per LINE, so the supplier filter has to narrow which lines come back, not just
        // which documents are eligible. Applied below, per line, via each line's own batch.
        IQueryable<Domain.Distribution.Distribution> distributions = db.Distributions.ApplyWarehouseScope(warehouseContext).AsNoTracking()
            .ApplyWarehouseFilter(query.WarehouseId)
            .Where(d => d.Status == DistributionStatus.Confirmed);

        if (query.FromDate is { } fromDate)
        {
            distributions = distributions.Where(d => d.DistributionDate >= fromDate);
        }

        if (query.ToDate is { } toDate)
        {
            distributions = distributions.Where(d => d.DistributionDate <= toDate);
        }

        if (query.BeneficiaryId is { } beneficiaryId)
        {
            distributions = distributions.Where(d => d.BeneficiaryId == beneficiaryId);
        }

        // Order on the raw joined tuple before the final Select - EF Core cannot translate an
        // OrderBy applied to a queryable already projected into a record (H17's own lesson,
        // CLAUDE.md).
        var joined = distributions
            .Join(db.DistributionItems.AsNoTracking(), d => d.Id, i => i.DistributionId, (d, i) => new { d, i })
            .Where(x => query.ProductId == null || x.i.ProductId == query.ProductId)
            .Join(db.ProductBatches.AsNoTracking(), x => x.i.BatchId, b => b.Id, (x, b) => new { x.d, x.i, b })
            .Where(x => query.SupplierId == null || x.b.SupplierId == query.SupplierId);

        int totalCount = await joined.CountAsync(ct);
        List<DistributionReportRow> items = await joined
            .OrderByDescending(x => x.d.DistributionNumber).ThenBy(x => x.i.Id)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(x => new DistributionReportRow(x.d.Id, x.d.DistributionNumber, x.d.WarehouseId, x.d.BeneficiaryId, x.d.DistributionDate, x.i.ProductId, x.i.Quantity))
            .ToListAsync(ct);

        return Result.Success(new DistributionReportListPage(items, totalCount));
    }
}

/// <summary>FR-RPT-007. Runs the same <see cref="NeedDueEvaluator"/> N7's own confirmation gate
/// uses, read-only, over every Active Need matching the filters - the report's own "gap" column is
/// <c>Entitlement - Issued</c>, the same shortfall FR-NED-005 records but never carries forward.
/// "Period" is <paramref name="GetNeedsFulfilmentReportQuery.EvaluatedAt"/> - the instant to
/// evaluate each Need's own current period at, defaulting to today.</summary>
#pragma warning disable AMS0002 // Org-wide by design - a Need has no WarehouseId of its own
// (BeneficiaryNeed carries no warehouse column), so its confirmed-distribution history
// necessarily spans every warehouse that ever served the beneficiary; never narrowed by the
// caller's own kept warehouses, the same reasoning as GetBeneficiaryDistributionHistoryHandler.
internal sealed class GetNeedsFulfilmentReportHandler(InventoryDbContext db, TimeProvider timeProvider, IBeneficiaryNeedReader needReader, IBeneficiaryDirectory beneficiaryDirectory)
    : IQueryHandler<GetNeedsFulfilmentReportQuery, NeedsFulfilmentListPage>
{
    public async Task<Result<NeedsFulfilmentListPage>> HandleAsync(GetNeedsFulfilmentReportQuery query, CancellationToken ct = default)
    {
        DateOnly evaluatedAt = query.EvaluatedAt ?? OrganizationCalendar.Today(timeProvider);
        NeedPeriodAnchor anchor = await InventorySettingsReader.GetEnumAsync(db, Domain.SettingKeys.NeedPeriodAnchor, NeedPeriodAnchor.Calendar, ct);

        // split-sup-ben Phase 4: BeneficiaryNeed/Beneficiary now live in their own module/schema.
        // GetActiveAllAsync() already filters to Active, matching this handler's own former
        // `Where(n => n.Status == NeedStatus.Active)`; the ProductId filter stays a plain
        // in-memory filter (already a bare Guid); the CaseTypeId filter resolves matching
        // beneficiary ids through IBeneficiaryDirectory first, then filters in memory too.
        IEnumerable<NeedSnapshot> needs = await needReader.GetActiveAllAsync(ct);
        if (query.ProductId is { } productId)
        {
            needs = needs.Where(n => n.ProductId == productId);
        }

        if (query.CaseTypeId is { } caseTypeId)
        {
            IReadOnlyList<Guid> matchingBeneficiaryIds = await beneficiaryDirectory.GetIdsByCaseTypeAsync(caseTypeId, ct);
            needs = needs.Where(n => matchingBeneficiaryIds.Contains(n.BeneficiaryId));
        }

        List<NeedSnapshot> candidates = [.. needs];

        // INV-FIX-5/M7: one grouped query for every candidate need's own confirmed-distribution
        // history, replacing the previous per-need query inside this loop (N+1). Stays org-wide -
        // a Need carries no WarehouseId of its own (N1's own shape).
        Guid[] candidateNeedIds = [.. candidates.Select(n => n.Id)];
        ILookup<Guid, ConfirmedDistributionRecord> historyByNeed = (await db.DistributionItems.AsNoTracking()
            .Where(i => i.NeedId != null && candidateNeedIds.Contains(i.NeedId.Value))
            .Join(db.Distributions.AsNoTracking().Where(d => d.Status == DistributionStatus.Confirmed), i => i.DistributionId, d => d.Id,
                (i, d) => new { NeedId = i.NeedId!.Value, d.DistributionDate, i.Quantity })
            .ToListAsync(ct))
            .ToLookup(x => x.NeedId, x => new ConfirmedDistributionRecord(x.DistributionDate, x.Quantity));

        List<NeedsFulfilmentRow> rows = [];
        foreach (NeedSnapshot need in candidates)
        {
            List<ConfirmedDistributionRecord> history = [.. historyByNeed[need.Id]];

            // NeedSnapshot carries Frequency/Status as strings - parsed back into Inventory's own
            // internal enum copies (see ConfirmDistributionHandler's own identical comment).
            if (!EnumInput.TryParseDefined(need.Frequency, out NeedFrequency frequency))
            {
                throw new InvalidOperationException($"NeedSnapshot.Frequency '{need.Frequency}' is not a valid NeedFrequency - contract drift.");
            }

            if (!EnumInput.TryParseDefined(need.Status, out NeedStatus status))
            {
                throw new InvalidOperationException($"NeedSnapshot.Status '{need.Status}' is not a valid NeedStatus - contract drift.");
            }

            NeedDueResult? due = NeedDueEvaluator.Evaluate(frequency, need.StartDate, need.EndDate, need.RequiredQuantity, status, anchor, evaluatedAt, history);
            if (due is not null && due.Remaining > 0)
            {
                rows.Add(new NeedsFulfilmentRow(need.Id, need.BeneficiaryId, need.ProductId, due.PeriodStart, due.PeriodEnd, due.Entitlement, due.Issued, due.Remaining));
            }
        }

        int totalCount = rows.Count;
        List<NeedsFulfilmentRow> page = [.. rows.OrderByDescending(r => r.Shortfall).ThenBy(r => r.NeedId).Skip(query.Page * query.PageSize).Take(query.PageSize)];

        return Result.Success(new NeedsFulfilmentListPage(page, totalCount));
    }
}
#pragma warning restore AMS0002

/// <summary>FR-RPT-008. A single beneficiary's own history, date-bounded - the report-shaped
/// sibling of N7's <c>GetBeneficiaryDistributionHistoryQuery</c> (unbounded, no paging).</summary>
#pragma warning disable AMS0002 // Org-wide by design - a beneficiary's own history is read by
// beneficiary id, never narrowed by the caller's own kept warehouses, the same shape as N7's
// GetBeneficiaryDistributionHistoryHandler.
internal sealed class GetBeneficiaryAssistanceReportHandler(InventoryDbContext db) : IQueryHandler<GetBeneficiaryAssistanceReportQuery, BeneficiaryAssistanceListPage>
{
    public async Task<Result<BeneficiaryAssistanceListPage>> HandleAsync(GetBeneficiaryAssistanceReportQuery query, CancellationToken ct = default)
    {
        // INV-FIX-2/M1: SupplierId filters per LINE below, not the whole document - same
        // reasoning as GetDistributionReportHandler's own correction above.
        IQueryable<Domain.Distribution.Distribution> distributions = db.Distributions.AsNoTracking()
            .Where(d => d.BeneficiaryId == query.BeneficiaryId && d.Status == DistributionStatus.Confirmed)
            .ApplyWarehouseFilter(query.WarehouseId);

        if (query.FromDate is { } fromDate)
        {
            distributions = distributions.Where(d => d.DistributionDate >= fromDate);
        }

        if (query.ToDate is { } toDate)
        {
            distributions = distributions.Where(d => d.DistributionDate <= toDate);
        }

        // Order on the raw joined tuple before the final Select - same reason as
        // GetDistributionReportHandler above.
        var joined = distributions
            .Join(db.DistributionItems.AsNoTracking(), d => d.Id, i => i.DistributionId, (d, i) => new { d, i })
            .Join(db.ProductBatches.AsNoTracking(), x => x.i.BatchId, b => b.Id, (x, b) => new { x.d, x.i, b })
            .Where(x => query.SupplierId == null || x.b.SupplierId == query.SupplierId);

        int totalCount = await joined.CountAsync(ct);
        List<BeneficiaryAssistanceRow> items = await joined
            .OrderByDescending(x => x.d.DistributionDate).ThenBy(x => x.i.Id)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(x => new BeneficiaryAssistanceRow(x.d.Id, x.d.DistributionNumber, x.d.DistributionDate, x.d.WarehouseId, x.i.ProductId, x.i.Quantity))
            .ToListAsync(ct);

        return Result.Success(new BeneficiaryAssistanceListPage(items, totalCount));
    }
}
#pragma warning restore AMS0002

/// <summary>FR-RPT-009. Valued and unvalued quantities reported separately per category
/// (FR-RCV-003) - a line whose batch carries no unit value contributes to
/// <see cref="AidValueRow.UnvaluedQuantity"/> only, never silently to zero value.</summary>
internal sealed class GetAidValueReportHandler(InventoryDbContext db, IWarehouseContext warehouseContext) : IQueryHandler<GetAidValueReportQuery, AidValueListPage>
{
    public async Task<Result<AidValueListPage>> HandleAsync(GetAidValueReportQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Distribution.Distribution> distributions = db.Distributions.ApplyWarehouseScope(warehouseContext).AsNoTracking()
            .ApplyWarehouseFilter(query.WarehouseId)
            .Where(d => d.Status == DistributionStatus.Confirmed);

        if (query.FromDate is { } fromDate)
        {
            distributions = distributions.Where(d => d.DistributionDate >= fromDate);
        }

        if (query.ToDate is { } toDate)
        {
            distributions = distributions.Where(d => d.DistributionDate <= toDate);
        }

        // Order the grouped queryable by g.Key before the final Select - same reason as
        // GetDistributionReportHandler above. The batch is already joined here, so supplierId
        // filters directly against x.b.SupplierId, same as GetCurrentStockReportHandler.
        var grouped = distributions
            .Join(db.DistributionItems.AsNoTracking(), d => d.Id, i => i.DistributionId, (d, i) => i)
            .Join(db.ProductBatches.AsNoTracking(), i => i.BatchId, b => b.Id, (i, b) => new { i, b })
            .Join(db.Products.AsNoTracking(), x => x.i.ProductId, p => p.Id, (x, p) => new { x.i, x.b, p.CategoryId })
            .Where(x => query.CategoryId == null || x.CategoryId == query.CategoryId)
            .Where(x => query.SupplierId == null || x.b.SupplierId == query.SupplierId)
            .GroupBy(x => x.CategoryId);

        int totalCount = await grouped.CountAsync(ct);
        List<AidValueRow> items = await grouped
            .OrderBy(g => g.Key)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(g => new AidValueRow(
                g.Key,
                g.Where(x => x.b.UnitValue != null).Sum(x => x.i.Quantity),
                g.Where(x => x.b.UnitValue != null).Sum(x => x.i.Quantity * x.b.UnitValue!.Value),
                g.Where(x => x.b.UnitValue == null).Sum(x => x.i.Quantity)))
            .ToListAsync(ct);

        return Result.Success(new AidValueListPage(items, totalCount));
    }
}
