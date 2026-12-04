using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Extras;

/// <summary>
/// KV2-K6 (BRD §10.4, FR-017 re-pointed to production lines): the extra's value and its approval rule (EX-2/EX-3), one place.
/// An extra's supply goes through its line: once approved it is an <c>IsExtra</c> ingredient row of the line (EX-4) and the
/// line's own supply plan / material request covers it - there is no separate extra request or extra PO any more.
/// </summary>
internal static class ExtraRules
{
    public const string ExtraRefType = "KitchenLineExtra";

    /// <summary>PWK D6: an approved extra on an open line is covered like the line's approval - the store's free extra first,
    /// then the line's own warehouse, at once (<see cref="Production.LineWarehouseTake"/>).</summary>
    public static async Task<Result> TakeFromLineWarehouseAsync(
        KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ProductionLine line, Guid extraId, DateTime now,
        CancellationToken ct)
    {
        if (await stock.GetStoreAsync(ct) is not { } store)
        {
            return Result.Success();
        }

        return await Production.LineWarehouseTake.TakeMissingAsync(db, stock, purchaseOrders, line, store.WarehouseId, ExtraRefType, extraId, now, ct);
    }

    public sealed record Valuation(decimal? UnitValue, decimal? Value, bool ApprovalRequired, decimal Limit, decimal Percent);

    /// <summary>EX-3: automatic within the limit (the EGP limit and the % of the line's frozen estimated material cost); an
    /// unknown value always needs approval.</summary>
    public static async Task<Valuation> ValueAsync(
        IKitchenStockPosting stock, IKitchenExtraSettingsReader settings, ProductionLine line, Guid itemId, decimal quantity, CancellationToken ct)
    {
        KitchenExtraLimits limits = await settings.GetAsync(ct);
        KitchenStoreInfo? store = await stock.GetStoreAsync(ct);
        IReadOnlyDictionary<Guid, decimal> rates = store is null ? new Dictionary<Guid, decimal>() : await stock.GetRatesAsync(store.WarehouseId, [itemId], ct);
        decimal? rate = rates.TryGetValue(itemId, out decimal r) && r > 0 ? r : null;
        decimal? value = rate is { } u ? decimal.Round(u * quantity, 2) : null;
        bool required = value is not { } v
            || v > limits.ApprovalLimit
            || line.EstCost is { } est && est > 0 && v > est * limits.ApprovalPercent / 100m;
        return new Valuation(rate, value, required, limits.ApprovalLimit, limits.ApprovalPercent);
    }

    /// <summary>EX-4: an approved extra becomes an extra ingredient row of its line.</summary>
    public static Result Apply(KitchenDbContext db, ProductionExtra extra, ProductionLine line)
    {
        Result<ProductionLineIngredient> row = ProductionLineIngredient.Create(
            // KV2-RV (23): the extra is spread over the servings still to produce, not over servings already cooked.
            line.Id, extra.ProductId, extra.Quantity, line.OpenServings > 0 ? line.OpenServings : line.PlannedServings, true, extra.Id, extra.ChargeToOverhead);
        if (row.IsFailure)
        {
            return row.Error;
        }

        db.ProductionLineIngredients.Add(row.Value!);
        extra.AttachLine(row.Value!.Id);
        return Result.Success();
    }

    public static Guid? Employee(ICurrentUser user) => Guid.TryParse(user.UserId, out Guid id) ? id : null;
}

internal sealed class PreviewProductionExtraValidator : AbstractValidator<PreviewProductionExtraQuery>
{
    public PreviewProductionExtraValidator() => RuleFor(q => q.Quantity).GreaterThan(0).LessThanOrEqualTo(1_000_000_000m).WithMessage("الكمية يجب أن تكون أكبر من صفر.");
}

/// <summary>EX-2: the value and its effect on the line's estimated cost per serving.</summary>
internal sealed class PreviewProductionExtraHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IKitchenExtraSettingsReader settings, ICurrentUser currentUser)
    : IQueryHandler<PreviewProductionExtraQuery, ProductionExtraPreview>
{
    public async Task<Result<ProductionExtraPreview>> HandleAsync(PreviewProductionExtraQuery query, CancellationToken ct = default)
    {
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking().FirstOrDefaultAsync(l => l.Id == query.LineId, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }

        ExtraRules.Valuation v = await ExtraRules.ValueAsync(stock, settings, line, query.ItemId, query.Quantity, ct);
        decimal? newPer = line.EstCost is { } est && v.Value is { } val ? decimal.Round((est + val) / line.PlannedServings, 4) : null;
        return CostVisibility.Redact(new ProductionExtraPreview(
            line.Id, query.ItemId, query.Quantity, v.UnitValue, v.Value, line.EstCost, line.EstPerServing, newPer, v.ApprovalRequired, v.Limit, v.Percent),
            CostVisibility.ExtraMoneyVisible(currentUser));
    }
}

internal sealed class GetProductionExtrasValidator : AbstractValidator<GetProductionExtrasQuery>
{
    public GetProductionExtrasValidator() =>
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined(s, out ExtraStatus _)).WithMessage("حالة الطلب غير صالحة.");
}

internal sealed class GetProductionExtrasHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ICurrentUser currentUser, TimeProvider time)
    : IQueryHandler<GetProductionExtrasQuery, IReadOnlyList<ProductionExtraSummary>>
{
    public async Task<Result<IReadOnlyList<ProductionExtraSummary>>> HandleAsync(GetProductionExtrasQuery query, CancellationToken ct = default)
    {
        IQueryable<ProductionExtra> rows = db.ProductionExtras.ApplyKitchenApprovalScope(kitchenContext, currentUser);
        if (query.LineId is { } l)
        {
            rows = rows.Where(x => x.ProductionLineId == l);
        }

        if (EnumInput.TryParseDefined(query.Status, out ExtraStatus status))
        {
            rows = rows.Where(x => x.Status == status);
        }

        return Result.Success(await ExtraReads.SummariesAsync(db, kitchenContext, stock, currentUser, time, rows.OrderByDescending(x => x.RequestedAtUtc).Take(500), ct));
    }
}

internal sealed class GetProductionExtraHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ICurrentUser currentUser, TimeProvider time)
    : IQueryHandler<GetProductionExtraQuery, ProductionExtraSummary>
{
    public async Task<Result<ProductionExtraSummary>> HandleAsync(GetProductionExtraQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<ProductionExtraSummary> rows = await ExtraReads.SummariesAsync(
            db, kitchenContext, stock, currentUser, time, db.ProductionExtras.ApplyKitchenApprovalScope(kitchenContext, currentUser).Where(x => x.Id == query.Id), ct);
        return rows.Count == 0 ? ExtraErrors.NotFound : rows[0];
    }
}

internal static class ExtraReads
{
    /// <summary>The rows with line, meal and item names, whether the caller may approve (an approver who is not the requester,
    /// SoD) and EX-6's «اقتراح تحديث الوصفة» (3+ approved extras of the same meal and item in 30 days).</summary>
    public static async Task<IReadOnlyList<ProductionExtraSummary>> SummariesAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ICurrentUser currentUser, TimeProvider time,
        IQueryable<ProductionExtra> query, CancellationToken ct)
    {
        List<ProductionExtra> rows = await query.AsNoTracking().ToListAsync(ct);
        if (rows.Count == 0)
        {
            return [];
        }

        List<Guid> lineIds = [.. rows.Select(x => x.ProductionLineId).Distinct()];
        List<Guid> mealIds = [.. rows.Select(x => x.MealId).Distinct()];
        var lineRows = await db.ProductionLines.AsNoTracking().Where(l => lineIds.Contains(l.Id)).Select(l => new { l.Id, l.Number, l.RunCount }).ToListAsync(ct);
        var lines = lineRows.ToDictionary(l => l.Id, l => l.Number);
        HashSet<Guid> runLines = [.. lineRows.Where(l => l.RunCount > 0).Select(l => l.Id)];
        Dictionary<Guid, string> meals = await db.Meals.AsNoTracking().Where(m => mealIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.NameAr, ct);
        var items = (await stock.GetItemsAsync([.. rows.Select(x => x.ProductId).Distinct()], ct)).ToDictionary(i => i.ItemId, i => i.NameAr);
        DateTime since = time.GetUtcNow().UtcDateTime.AddDays(-30);
        HashSet<(Guid, Guid)> repeats = [.. (await db.ProductionExtras.ApplyKitchenScope(kitchenContext).AsNoTracking()
                .Where(x => x.Status == ExtraStatus.Approved && x.RequestedAtUtc >= since && mealIds.Contains(x.MealId))
                .GroupBy(x => new { x.MealId, x.ProductId }).Where(g => g.Count() >= 3).Select(g => g.Key).ToListAsync(ct))
            .Select(k => (k.MealId, k.ProductId))];
        Guid? me = ExtraRules.Employee(currentUser);
        bool approver = currentUser.HasPermission(KitchenPermissions.Extras.Approve);
        bool money = CostVisibility.ExtraMoneyVisible(currentUser);
        return [.. rows.Select(x => new ProductionExtraSummary(
            x.Id, x.Number, x.ProductionLineId, lines.GetValueOrDefault(x.ProductionLineId), x.MealId, meals.GetValueOrDefault(x.MealId), x.ProductId,
            items.GetValueOrDefault(x.ProductId), x.Kind.ToString(), x.Quantity, x.ReasonCategory.ToString(), x.ReasonText, x.Charge.ToString(), money ? x.EstimatedValue : null,
            x.ApprovalRequired, x.Status.ToString(), x.RequestedByEmployeeId, x.RequestedAtUtc, x.DecidedByEmployeeId, x.DecidedAtUtc, x.DecisionNote,
            approver && x.Status == ExtraStatus.PendingApproval && x.RequestedByEmployeeId != me, repeats.Contains((x.MealId, x.ProductId)),
            // CancelProductionExtra's state rule: pending, or approved while its line has not run (else 409 Extra.AlreadyInUse).
            x.Status == ExtraStatus.PendingApproval || x.Status == ExtraStatus.Approved && !runLines.Contains(x.ProductionLineId)))];
    }
}

internal sealed class RejectProductionExtraValidator : AbstractValidator<RejectProductionExtraCommand>
{
    public RejectProductionExtraValidator() => RuleFor(c => c.Note).NotEmpty().WithMessage("سبب الرفض مطلوب.").MaximumLength(500);
}

/// <summary>EX-3: an approver (not the requester) rejects a pending extra; nothing was added to the line.</summary>
internal sealed class RejectProductionExtraHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<RejectProductionExtraCommand>
{
    public async Task<Result> HandleAsync(RejectProductionExtraCommand command, CancellationToken ct = default)
    {
        ProductionExtra? extra = await db.ProductionExtras.ApplyKitchenApprovalScope(kitchenContext, currentUser).FirstOrDefaultAsync(x => x.Id == command.Id, ct);
        if (extra is null)
        {
            return ExtraErrors.NotFound;
        }

        if (ExtraRules.Employee(currentUser) is not { } me)
        {
            return DomainErrors.IdRequired;
        }

        if (me == extra.RequestedByEmployeeId)
        {
            return ExtraErrors.SelfApproval;
        }

        Result rejected = extra.Reject(me, time.GetUtcNow().UtcDateTime, command.Note ?? string.Empty);
        if (rejected.IsFailure)
        {
            return rejected;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>The one writer of the extras status history (domain event, in the same transaction).</summary>
internal sealed class ProductionExtraStatusHistoryHandler(KitchenDbContext db, ICurrentUser currentUser, TimeProvider time)
    : IDomainEventHandler<ProductionExtraStatusChanged>
{
    public Task Handle(ProductionExtraStatusChanged domainEvent, CancellationToken ct)
    {
        Guid? employee = domainEvent.BySystem ? null : ExtraRules.Employee(currentUser);
        db.ProductionExtraStatusHistory.Add(ProductionExtraStatusHistory.Record(
            domainEvent.ExtraId, domainEvent.FromStatus, domainEvent.ToStatus, time.GetUtcNow().UtcDateTime, employee, domainEvent.Note));
        return Task.CompletedTask;
    }
}

internal sealed class GetProductionExtraBadgeHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser)
    : IQueryHandler<GetProductionExtraBadgeQuery, ProductionExtraBadge>
{
    public async Task<Result<ProductionExtraBadge>> HandleAsync(GetProductionExtraBadgeQuery query, CancellationToken ct = default)
    {
        Guid? me = ExtraRules.Employee(currentUser);
        int pendingApproval = currentUser.HasPermission(KitchenPermissions.Extras.Approve)
            ? await db.ProductionExtras.ApplyKitchenApprovalScope(kitchenContext, currentUser).AsNoTracking()
                .CountAsync(x => x.Status == ExtraStatus.PendingApproval && x.RequestedByEmployeeId != me, ct)
            : 0;
        int pendingMine = me is null ? 0 : await db.ProductionExtras.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .CountAsync(x => x.Status == ExtraStatus.PendingApproval && x.RequestedByEmployeeId == me, ct);
        return new ProductionExtraBadge(pendingApproval, pendingMine);
    }
}
