using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Validation;
using Finance.Contracts.Events;
using Finance.Contracts.Funds;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Settings;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Production;

internal sealed class CreateProductionLineValidator : AbstractValidator<CreateProductionLineCommand>
{
    public CreateProductionLineValidator()
    {
        RuleFor(l => l.MealId).NotEmpty().WithMessage("اختر الوجبة.");
        RuleFor(l => l.Servings).InclusiveBetween(1, ProductionRules.MaxServings).WithMessage("عدد الحصص يجب أن يكون عددًا صحيحًا أكبر من صفر.");
        RuleFor(l => l.NameAr).MaximumLength(ProductionLine.NameMaxLength).WithMessage("اسم البند طويل جدًا (120 حرفًا على الأكثر).");
        RuleFor(l => l.Notes).MaximumLength(ProductionLine.NotesMaxLength).WithMessage("الملاحظات طويلة جدًا (500 حرف على الأكثر).");
    }
}

/// <summary>D3/D4: a standalone Draft line. Its fund and warehouse are the given ones, else the production settings' defaults.</summary>
internal sealed class CreateProductionLineHandler(
    KitchenDbContext db, ISupplierDirectory suppliers, IFundDirectory funds, IWarehouseDirectory warehouses)
    : ICommandHandler<CreateProductionLineCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateProductionLineCommand command, CancellationToken ct = default)
    {
        ProductionSetting? settings = await db.ProductionSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == ProductionSetting.SingletonId, ct);
        Guid? fundId = command.FundId ?? settings?.DefaultFundId;
        Guid? warehouseId = command.WarehouseId
            ?? await db.KitchenWarehouses.AsNoTracking().Where(k => k.IsDefault).Select(k => (Guid?)k.WarehouseId).FirstOrDefaultAsync(ct);
        Result sources = await LineSources.CheckAsync(db, funds, warehouses, fundId, warehouseId, ct);
        if (sources.IsFailure)
        {
            return sources.Error;
        }

        Result<ProductionLine> line = await ProductionRules.NewLineAsync(db, suppliers, command, fundId, warehouseId, ct);
        if (line.IsFailure)
        {
            return line.Error;
        }

        await db.SaveChangesAsync(ct);
        return line.Value!.Id;
    }
}

internal sealed class UpdateProductionLineValidator : AbstractValidator<UpdateProductionLineCommand>
{
    public UpdateProductionLineValidator()
    {
        RuleFor(c => c.Servings).InclusiveBetween(1, ProductionRules.MaxServings).WithMessage("عدد الحصص يجب أن يكون عددًا صحيحًا أكبر من صفر.");
        RuleFor(c => c.Notes).MaximumLength(ProductionLine.NotesMaxLength).WithMessage("الملاحظات طويلة جدًا (500 حرف على الأكثر).");
    }
}

/// <summary>A Draft line: servings, date and recipe version.</summary>
internal sealed class UpdateProductionLineHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IFundDirectory funds, IWarehouseDirectory warehouses, TimeProvider time)
    : ICommandHandler<UpdateProductionLineCommand>
{
    public async Task<Result> HandleAsync(UpdateProductionLineCommand command, CancellationToken ct = default)
    {
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(l => l.Id == command.Id, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }


        Result<Guid> recipe = await ProductionRules.RecipeAsync(db, line.MealId, command.RecipeVersionId ?? line.RecipeVersionId, ct);
        if (recipe.IsFailure)
        {
            return recipe.Error;
        }

        if (command.SetSources)
        {
            // KL-A6: an unchanged warehouse is not re-checked against the list (a line keeps one that was removed later).
            Result sources = await LineSources.CheckAsync(
                db, funds, warehouses, command.FundId, command.WarehouseId == line.WarehouseId ? null : command.WarehouseId, ct);
            if (sources.IsFailure)
            {
                return sources;
            }

            Guid? oldFundId = line.FundId;
            Result set = line.SetFundAndWarehouse(command.FundId, command.WarehouseId);
            if (set.IsFailure)
            {
                return set;
            }

            // INT-2: the line's other costs are paid from its fund - their expenses follow a new fund (Finance moves a
            // Draft and flags a submitted one).
            if (line.FundId is Guid newFundId && newFundId != oldFundId)
            {
                List<Kitchen.Domain.Lines.LineOtherCost> costs = await db.LineOtherCosts.Where(c => c.LineId == line.Id && c.RemovedAtUtc == null).ToListAsync(ct);
                foreach (Kitchen.Domain.Lines.LineOtherCost cost in costs)
                {
                    db.Outbox().Enqueue(new KitchenOtherCostChanged(
                        Guid.CreateVersion7(), time.GetUtcNow(), cost.Id, cost.ExpenseId, line.Number, cost.NameAr, cost.Total, cost.Note, newFundId));
                }
            }
        }

        if (command.SetNotes && line.SetNotes(command.Notes) is { IsFailure: true } notes)
        {
            return notes;
        }

        if (line.Status == ProductionLineStatus.Draft)
        {
            Result updated = line.UpdateDraft(command.Servings, command.PlannedDate, recipe.Value);
            if (updated.IsFailure)
            {
                return updated;
            }
        }
        else if (!command.SetSources && !command.SetNotes)
        {
            return LineErrors.NotDraft;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>PQ-12 (D2): the line's sponsor (any time - its runs, batches and distributions follow it).</summary>
internal sealed class SetLineSponsorHandler(KitchenDbContext db, IKitchenContext kitchenContext, ISupplierDirectory suppliers)
    : ICommandHandler<SetLineSponsorCommand>
{
    public async Task<Result> HandleAsync(SetLineSponsorCommand command, CancellationToken ct = default)
    {
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(l => l.Id == command.Id, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }


        if (await Sponsors.CheckAsync(suppliers, command.SponsorSupplierId, ct) is { IsFailure: true } sponsor)
        {
            return sponsor.Error;
        }

        line.SetSponsor(command.SponsorSupplierId);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class RenameProductionLineValidator : AbstractValidator<RenameProductionLineCommand>
{
    public RenameProductionLineValidator() =>
        RuleFor(c => c.NameAr).MaximumLength(ProductionLine.NameMaxLength).WithMessage("اسم البند طويل جدًا (120 حرفًا على الأكثر).");
}

/// <summary>A line's own name (any status; empty = the meal's name is shown).</summary>
internal sealed class RenameProductionLineHandler(KitchenDbContext db, IKitchenContext kitchenContext) : ICommandHandler<RenameProductionLineCommand>
{
    public async Task<Result> HandleAsync(RenameProductionLineCommand command, CancellationToken ct = default)
    {
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(l => l.Id == command.Id, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }


        Result renamed = line.Rename(command.NameAr);
        if (renamed.IsFailure)
        {
            return renamed;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------------------------------------------------------------- reads

internal sealed class GetProductionLineNamesValidator : AbstractValidator<GetProductionLineNamesQuery>
{
    public GetProductionLineNamesValidator() => RuleFor(q => q.Ids).Must(i => i.Count <= 150).WithMessage("حد أقصى 150 معرّفًا.");
}

internal sealed class GetProductionLineNamesHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetProductionLineNamesQuery, IReadOnlyList<ProductionLineName>>
{
    public async Task<Result<IReadOnlyList<ProductionLineName>>> HandleAsync(GetProductionLineNamesQuery query, CancellationToken ct = default)
    {
        List<Guid> ids = [.. query.Ids.Distinct()];
        var lines = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(l => ids.Contains(l.Id))
            .Select(l => new { l.Id, l.Number, l.NameAr, l.MealId }).ToListAsync(ct);
        List<Guid> meals = [.. lines.Select(l => l.MealId).Distinct()];
        Dictionary<Guid, string> mealNames = await db.Meals.AsNoTracking().Where(m => meals.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.NameAr, ct);
        return lines.OrderBy(l => l.Number, StringComparer.Ordinal)
            .Select(l => new ProductionLineName(l.Id, l.Number, l.NameAr ?? mealNames.GetValueOrDefault(l.MealId)))
            .ToList();
    }
}

internal sealed class GetProductionLinesValidator : AbstractValidator<GetProductionLinesQuery>
{
    public GetProductionLinesValidator()
    {
        RuleFor(q => q.Status).Must(s => LineFilters.TryStatuses(s, out _)).WithMessage("حالة البند غير صالحة.");
        RuleFor(q => q.To).GreaterThanOrEqualTo(q => q.From).When(q => q.From is not null && q.To is not null).WithMessage("تاريخ النهاية قبل البداية.");
        RuleFor(q => q.Search).MaximumLength(100);
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
    }
}

/// <summary>K-R0: the lines list's filters, one place - the list and its facets read the same WHERE (the RD2 rule).</summary>
internal static class LineFilters
{
    public static bool TryStatuses(string? value, out List<ProductionLineStatus> statuses)
    {
        statuses = [];
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        foreach (string part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!EnumInput.TryParseDefined(part, out ProductionLineStatus s))
            {
                return false;
            }

            // KPW: a display status stands for every stored value shown as it (an old stored name still filters as itself).
            statuses.AddRange(LineStatusView.StoredFor(s));
        }

        return true;
    }

    public static IQueryable<ProductionLine> Apply(
        KitchenDbContext db, IKitchenContext kitchenContext, GetProductionLinesQuery query, bool withStatus)
    {
        IQueryable<ProductionLine> lines = db.ProductionLines.ApplyKitchenScope(kitchenContext);
        (Guid? f, Guid? w, Guid? m, DateOnly? from, DateOnly? to) = (query.FundId, query.WarehouseId, query.MealId, query.From, query.To);
        lines = lines.Where(l => (f == null || l.FundId == f) && (w == null || l.WarehouseId == w) && (m == null || l.MealId == m)
            && (from == null || l.PlannedDate >= from) && (to == null || l.PlannedDate <= to));
        if (withStatus && TryStatuses(query.Status, out List<ProductionLineStatus> statuses) && statuses.Count > 0)
        {
            lines = lines.Where(l => statuses.Contains(l.Status));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            string term = query.Search.Trim();
            string pattern = LikePattern.Contains(term)!;
            IQueryable<Guid> meals = db.Meals.Where(m => EF.Functions.ILike(m.NameAr, pattern, LikePattern.EscapeChar)).Select(m => m.Id);
            lines = lines.Where(l => EF.Functions.ILike(l.Number, pattern, LikePattern.EscapeChar) || meals.Contains(l.MealId)
                || l.NameAr != null && EF.Functions.ILike(l.NameAr, pattern, LikePattern.EscapeChar));
        }

        return lines;
    }
}

/// <summary>KW2: the lines list for the «بنود الإنتاج» page - one scoped query, then the shared name lookups. With a page
/// (K-R0) it answers that page; without one, the newest 500 (X-Total-Count says how many match).</summary>
internal sealed class GetProductionLinesHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, IFundDirectory funds, IWarehouseDirectory warehouses)
    : IQueryHandler<GetProductionLinesQuery, IReadOnlyList<ProductionLineSummary>>
{
    private const int Max = 500;

    public async Task<Result<IReadOnlyList<ProductionLineSummary>>> HandleAsync(GetProductionLinesQuery query, CancellationToken ct = default)
    {
        IQueryable<ProductionLine> lines = LineFilters.Apply(db, kitchenContext, query, withStatus: true);
        int total = await lines.CountAsync(ct);
        IQueryable<ProductionLine> ordered = lines.OrderByDescending(l => l.PlannedDate).ThenByDescending(l => l.Number).ThenBy(l => l.Id);
        List<Guid> ids = query.Page is { } page
            ? await ordered.Skip(page * (query.PageSize ?? OptionalPaging.DefaultPageSize)).Take(query.PageSize ?? OptionalPaging.DefaultPageSize).Select(l => l.Id).ToListAsync(ct)
            : await ordered.Take(Max).Select(l => l.Id).ToListAsync(ct);
        List<ProductionLineSummary> rows = await ProductionReads.NamedAsync(
            await ProductionReads.LinesAsync(db, db.ProductionLines.ApplyKitchenScope(kitchenContext).Where(l => ids.Contains(l.Id)), ct), funds, warehouses, ct);
        bool money = CostVisibility.Visible(currentUser);
        return new PagedList<ProductionLineSummary>(
            [.. rows.OrderByDescending(l => l.PlannedDate).ThenByDescending(l => l.Number, StringComparer.Ordinal).ThenBy(l => l.Id).Select(l => CostVisibility.Redact(l, money))], total);
    }
}

/// <summary>K-R0: the status counts of the lines list (every filter but the status).</summary>
internal sealed class GetProductionLineFacetsHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetProductionLineFacetsQuery, ProductionLineFacets>
{
    public async Task<Result<ProductionLineFacets>> HandleAsync(GetProductionLineFacetsQuery query, CancellationToken ct = default)
    {
        IQueryable<ProductionLine> lines = LineFilters.Apply(db, kitchenContext, query.Filter, withStatus: false);
        var counts = await lines.GroupBy(l => l.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        IReadOnlyDictionary<string, int> status = counts.GroupBy(c => LineStatusView.Display(c.Key))
            .ToDictionary(g => g.Key.ToString(), g => g.Sum(c => c.Count));
        return new ProductionLineFacets(counts.Sum(c => c.Count), new Dictionary<string, IReadOnlyDictionary<string, int>> { ["status"] = status });
    }
}

/// <summary>A line with its ingredients' §12.3 balance, its material requests, movements and status history.</summary>
internal sealed class GetProductionLineHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ICurrentUser currentUser,
    IFundDirectory funds, IWarehouseDirectory warehouses)
    : IQueryHandler<GetProductionLineQuery, ProductionLineDetail>
{
    public async Task<Result<ProductionLineDetail>> HandleAsync(GetProductionLineQuery query, CancellationToken ct = default)
    {
        List<ProductionLineSummary> rows = await ProductionReads.LinesAsync(db, db.ProductionLines.ApplyKitchenScope(kitchenContext).Where(l => l.Id == query.Id), ct);
        if (rows.Count == 0)
        {
            return LineErrors.NotFound;
        }

        rows = await ProductionReads.NamedAsync(rows, funds, warehouses, ct);

        ProductionLineSummary line = rows[0];
        List<ProductionLineIngredient> ingredients = await LineMaterials.IngredientsAsync(db, [query.Id], ct);
        var balances = (await LineMaterials.BalancesAsync(db, [query.Id], ct)).ToDictionary(b => b.ItemId);
        var pending = (await LineMaterials.PendingAsync(db, stock, purchaseOrders, [query.Id], ct)).ToDictionary(p => p.ItemId);
        List<Guid> itemIds = [.. ingredients.Select(i => i.ItemId).Union(balances.Keys).Distinct()];
        var names = (await stock.GetItemsAsync(itemIds, ct)).ToDictionary(i => i.ItemId, i => i.NameAr);

        List<LineIngredientItem> items = [.. ingredients.OrderBy(i => i.IsExtra).ThenBy(i => names.GetValueOrDefault(i.ItemId), StringComparer.Ordinal).Select(i =>
        {
            LineItemBalance b = balances.GetValueOrDefault(i.ItemId) ?? new LineItemBalance(query.Id, i.ItemId, 0, 0, 0, 0, 0, 0, 0);
            LinePending? p = pending.GetValueOrDefault(i.ItemId);
            return new LineIngredientItem(
                i.ItemId, names.GetValueOrDefault(i.ItemId), i.PlannedPerServing, i.PlannedTotal, i.IsExtra, i.ExtraId, i.ChargeToOverhead, b.Received, b.FromShared,
                b.Returned, b.Consumed, b.Wasted, b.Released, b.ReceiptCancelled, b.Retained, (p?.TransferPending ?? 0) + (p?.PurchasePending ?? 0));
        })];

        List<LineMovementItem> movements = await db.LineMaterialMovements.AsNoTracking().Where(m => m.LineId == query.Id).OrderBy(m => m.AtUtc).ThenBy(m => m.Id)
            .Select(m => new LineMovementItem(m.Id, m.ItemId, m.Kind.ToString(), m.Qty, m.Value, m.InvDocumentId, m.InvDocumentNumber, m.SourceType, m.SourceId, m.AtUtc))
            .ToListAsync(ct);
        List<ProductionLineStatusHistory> history = await db.ProductionLineStatusHistory.AsNoTracking().Where(h => h.LineId == query.Id)
            .OrderBy(h => h.AtUtc).ThenBy(h => h.Id).ToListAsync(ct);
        IReadOnlyList<MaterialRequestSummary> requests = await MaterialRequestReads.SummariesAsync(
            db, kitchenContext, stock, purchaseOrders, db.MaterialRequests.ApplyKitchenScope(kitchenContext).Where(r => r.LineId == query.Id), ct);
        bool cost = CostVisibility.Visible(currentUser);
        return new ProductionLineDetail(
            CostVisibility.Redact(line, cost), items, requests, [.. movements.Select(m => CostVisibility.Redact(m, cost))],
            [.. history.Select(h => new LineStatusItem(h.FromStatus?.ToString(), h.ToStatus.ToString(), h.Note, h.EmployeeId, h.AtUtc))]);
    }
}
