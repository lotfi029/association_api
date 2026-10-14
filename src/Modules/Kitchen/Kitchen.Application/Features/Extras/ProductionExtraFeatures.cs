using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Hr.Contracts;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Costing;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Production;
using Kitchen.Infrastructure.Seasons;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Extras;

/// <summary>KX: the shared input rules of an extra (FR-017.2b, X-D6/X-D7). The reason and its text are checked by the
/// handler, not FluentValidation, so the 400 carries the stable codes <c>Extra.ReasonRequired</c> /
/// <c>Extra.ReasonTextRequired</c> (a validator's code is the property name - the KFIX-1/F5 lesson).</summary>
internal static class ExtraInput
{
    public static Result<(ExtraReason Reason, string Text, ExtraCharge Charge)> Read(string? reason, string? text, string? charge)
    {
        if (!EnumInput.TryParseDefined(reason, out ExtraReason category))
        {
            return Result.Failure<(ExtraReason, string, ExtraCharge)>(ExtraErrors.ReasonRequired);
        }

        string trimmed = text?.Trim() ?? string.Empty;
        if (trimmed.Length is < ProductionExtra.ReasonTextMin or > ProductionExtra.ReasonTextMax)
        {
            return Result.Failure<(ExtraReason, string, ExtraCharge)>(ExtraErrors.ReasonTextRequired);
        }

        return Result.Success((category, trimmed, ChargeOrDefault(charge, category)));
    }

    /// <summary>X-D6: Packaging defaults to kitchen overhead, every other reason to the production.</summary>
    public static ExtraCharge ChargeOrDefault(string? charge, ExtraReason? reason) =>
        EnumInput.TryParseDefined(charge, out ExtraCharge parsed)
            ? parsed
            : reason == ExtraReason.Packaging ? ExtraCharge.KitchenOverhead : ExtraCharge.Production;

    public static bool ChargeValid(string? charge) => charge is null || EnumInput.TryParseDefined<ExtraCharge>(charge, out _);
}

internal sealed class PreviewProductionExtraValidator : AbstractValidator<PreviewProductionExtraQuery>
{
    public PreviewProductionExtraValidator()
    {
        RuleFor(q => q.ProductionOrderId).NotEmpty().WithMessage("اختر الوجبة (أمر الإنتاج).");
        RuleFor(q => q.ProductId).NotEmpty().WithMessage("اختر المادة.");
        RuleFor(q => q.Quantity).GreaterThan(0).WithMessage("الكمية يجب أن تكون أكبر من صفر.")
            .PrecisionScale(18, 3, true).WithMessage("الكمية بحد أقصى ثلاث خانات عشرية.")
            .LessThanOrEqualTo(1_000_000_000m).WithMessage("الكمية كبيرة جدًا.");
        RuleFor(q => q.Charge).Must(ExtraInput.ChargeValid).WithMessage("طريقة التحميل غير صحيحة.");
    }
}

internal sealed class CreateProductionExtraValidator : AbstractValidator<CreateProductionExtraCommand>
{
    public CreateProductionExtraValidator()
    {
        RuleFor(c => c.ProductionOrderId).NotEmpty().WithMessage("اختر الوجبة (أمر الإنتاج).");
        RuleFor(c => c.ProductId).NotEmpty().WithMessage("اختر المادة.");
        RuleFor(c => c.Quantity).GreaterThan(0).WithMessage("الكمية يجب أن تكون أكبر من صفر.")
            .PrecisionScale(18, 3, true).WithMessage("الكمية بحد أقصى ثلاث خانات عشرية.")
            .LessThanOrEqualTo(1_000_000_000m).WithMessage("الكمية كبيرة جدًا.");
        RuleFor(c => c.Charge).Must(ExtraInput.ChargeValid).WithMessage("طريقة التحميل غير صحيحة.");
    }
}

/// <summary>KX (plan §3.1): the preview - a query, so no transaction and no lock (exec review note); the figures are
/// recomputed at create and at approval. Read scope: the caller's kitchens.</summary>
internal sealed class PreviewProductionExtraHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, IKitchenStoreStockReader stores, IIngredientValueSource values,
    IKitchenExtraSettingsReader settings, IPurchaseOrderDirectory purchaseOrders, IProductDirectory products, TimeProvider timeProvider)
    : IQueryHandler<PreviewProductionExtraQuery, ProductionExtraPreview>
{
    public async Task<Result<ProductionExtraPreview>> HandleAsync(PreviewProductionExtraQuery query, CancellationToken ct = default)
    {
        ProductionOrder? order = await db.ProductionOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == query.ProductionOrderId, ct);
        if (order is null)
        {
            return Result.Failure<ProductionExtraPreview>(ProductionErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, kitchenContext, order.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<ProductionExtraPreview>(scope.Error);
        }

        ProductionPlan? plan = order.PlanLineId is { } planLineId
            ? await db.ProductionPlanLines.Where(l => l.Id == planLineId).Join(db.ProductionPlans, l => l.PlanId, p => p.Id, (l, p) => p)
                .AsNoTracking().FirstOrDefaultAsync(ct)
            : null;
        if (query.PlanId is { } planId && plan?.Id != planId)
        {
            return Result.Failure<ProductionExtraPreview>(ExtraErrors.MealNotInProduction);
        }

        ProductRef? product = (await products.GetAsync([query.ProductId], ct)).FirstOrDefault();
        if (product is null || !product.IsActive)
        {
            return Result.Failure<ProductionExtraPreview>(ExtraErrors.ProductInactive);
        }

        var calculator = new ExtraCalculator(db, kitchenContext, currentUser, stores, values, settings, purchaseOrders, timeProvider);
        ExtraEstimate estimate = await calculator.EstimateAsync(order, plan, query.ProductId, query.Quantity, null, ct);
        string mealName = (await calculator.MealAsync(order.MealId, ct))?.NameAr ?? string.Empty;
        ExtraCharge charge = ExtraInput.ChargeOrDefault(query.Charge, null);
        decimal? perMeal = estimate.Value is { } value
            ? charge == ExtraCharge.KitchenOverhead ? 0 : Math.Round(value / order.Servings, 4)
            : null;

        return Result.Success(new ProductionExtraPreview(
            new ExtraMealRef(order.Id, order.MealId, mealName, order.Servings), estimate.Kind.ToString(), product.UnitNameAr, product.AllowsFractions,
            estimate.FromKitchen, estimate.FromStore, estimate.ToPurchase, estimate.UnitValue, estimate.Value, perMeal,
            estimate.ApprovalRequired, estimate.ApprovalReason, estimate.Limits.ApprovalLimit, estimate.Limits.ApprovalPercent,
            estimate.PlannedMaterialCost, estimate.Warnings));
    }
}

/// <summary>
/// KX (plan §3.2): create an extra on one open production order. Order of checks: the reason and its text (400,
/// <c>Extra.ReasonRequired</c>/<c>Extra.ReasonTextRequired</c>) → the order's kitchen scope (404; an inactive kitchen 409)
/// → <c>KitchenReadinessLock</c> (the first write, before any save - the lock rule) → state (409: R6's plan check, the
/// order open, an Active season, the product active and its fractions). Then the split and value are recomputed under the
/// lock (<see cref="ExtraCalculator"/>), the <c>KXR_</c> number taken, and the extra saved: <b>Approved</b> by the system
/// when no approval is needed (X-D2 - §3.4 applied in the same transaction, <see cref="ExtraApplication"/>), otherwise
/// <b>PendingApproval</b> with nothing reserved.
/// </summary>
internal sealed class CreateProductionExtraHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, IKitchenStoreStockReader stores, IIngredientValueSource values,
    IKitchenExtraSettingsReader settings, IPurchaseOrderDirectory purchaseOrders, IProductDirectory products, IWarehouseDirectory warehouses,
    TimeProvider timeProvider)
    : ICommandHandler<CreateProductionExtraCommand, ProductionExtraCreated>
{
    public async Task<Result<ProductionExtraCreated>> HandleAsync(CreateProductionExtraCommand command, CancellationToken ct = default)
    {
        Result<(ExtraReason Reason, string Text, ExtraCharge Charge)> input = ExtraInput.Read(command.ReasonCategory, command.ReasonText, command.Charge);
        if (input.IsFailure)
        {
            return Result.Failure<ProductionExtraCreated>(input.Error);
        }

        ProductionOrder? order = await db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == command.ProductionOrderId, ct);
        if (order is null)
        {
            return Result.Failure<ProductionExtraCreated>(ProductionErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, order.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<ProductionExtraCreated>(scope.Error);
        }

        await KitchenReadinessLock.AcquireAsync(db, order.KitchenId, ct);

        ProductionPlan? plan = order.PlanLineId is { } planLineId
            ? await db.ProductionPlanLines.Where(l => l.Id == planLineId).Join(db.ProductionPlans, l => l.PlanId, p => p.Id, (l, p) => p).FirstOrDefaultAsync(ct)
            : null;
        // R6: from the plan page the meal must be one of THAT plan's open orders (the lookup offers only those).
        if (command.PlanId is { } planId && (plan?.Id != planId || order.Status == ProductionOrderStatus.Cancelled))
        {
            return Result.Failure<ProductionExtraCreated>(ExtraErrors.MealNotInProduction);
        }

        if (!order.IsOpen)
        {
            return Result.Failure<ProductionExtraCreated>(ExtraErrors.OrderNotOpen);
        }

        Result season = await SeasonGuard.RequireActiveAsync(db, order.KitchenId, ct);
        if (season.IsFailure)
        {
            return Result.Failure<ProductionExtraCreated>(season.Error);
        }

        ProductRef? product = (await products.GetAsync([command.ProductId], ct)).FirstOrDefault();
        if (product is null || !product.IsActive)
        {
            return Result.Failure<ProductionExtraCreated>(ExtraErrors.ProductInactive);
        }

        if (!product.AllowsFractions && command.Quantity != decimal.Truncate(command.Quantity))
        {
            return Result.Failure<ProductionExtraCreated>(ExtraErrors.FractionNotAllowed);
        }

        var calculator = new ExtraCalculator(db, kitchenContext, currentUser, stores, values, settings, purchaseOrders, timeProvider);
        ExtraEstimate estimate = await calculator.EstimateAsync(order, plan, command.ProductId, command.Quantity, null, ct);

        string number = await DocumentNumbering.NextAsync(db, "kxr_number_seq", "KXR", 6, ct);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        var extra = ProductionExtra.Create(
            number, order.KitchenId, plan?.Id, order.Id, order.MealId, command.ProductId, estimate.Kind, command.Quantity,
            input.Value.Reason, input.Value.Text, input.Value.Charge, Guid.Parse(currentUser.UserId!), now);
        extra.SetSplit(estimate.FromKitchen, estimate.FromStore, estimate.ToPurchase, estimate.UnitValue, estimate.Value, estimate.ApprovalRequired);
        db.ProductionExtras.Add(extra);

        if (!estimate.ApprovalRequired)
        {
            extra.ApproveWithinLimit(now);
            Result applied = await new ExtraApplication(db, stores, warehouses, timeProvider).ApplyAsync(extra, order, plan, command.StoreWarehouseId, ct);
            if (applied.IsFailure)
            {
                return Result.Failure<ProductionExtraCreated>(applied.Error);
            }
        }

        await db.SaveChangesAsync(ct);
        if (extra.Status == ExtraStatus.Approved)
        {
            await ProductionReadinessService.RefreshForKitchenAsync(db, purchaseOrders, order.KitchenId, OrganizationCalendar.Today(timeProvider), ct);
            await db.SaveChangesAsync(ct);
        }

        return Result.Success(new ProductionExtraCreated(extra.Id, extra.Number, extra.Status.ToString()));
    }
}

internal sealed class GetProductionExtrasValidator : AbstractValidator<GetProductionExtrasQuery>
{
    public GetProductionExtrasValidator()
    {
        RuleFor(q => q.Status).Must(s => s is null or "open" or "all" || EnumInput.TryParseDefined<ExtraStatus>(s, out _))
            .WithMessage("الحالة غير صحيحة.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithMessage("تاريخ البداية بعد تاريخ النهاية.");
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
    }
}

/// <summary>KX (plan §3.7): the extras list - an approver sees every kitchen (C1), everyone else their kitchens. Ordered
/// newest first, ending on the id (a unique key, RV6).</summary>
internal sealed class GetProductionExtrasHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, IProductDirectory products)
    : IQueryHandler<GetProductionExtrasQuery, IReadOnlyList<ProductionExtraSummary>>
{
    public async Task<Result<IReadOnlyList<ProductionExtraSummary>>> HandleAsync(GetProductionExtrasQuery query, CancellationToken ct = default)
    {
        IQueryable<ProductionExtra> extras = db.ProductionExtras.AsNoTracking().ApplyKitchenApprovalScope(kitchenContext, currentUser);
        extras = query.Status switch
        {
            null or "open" => extras.Where(e => e.Status == ExtraStatus.PendingApproval || e.Status == ExtraStatus.Approved),
            "all" => extras,
            _ => EnumInput.TryParseDefined(query.Status, out ExtraStatus status) ? extras.Where(e => e.Status == status) : extras,
        };
        if (query.KitchenId is { } kitchenId)
        {
            extras = extras.Where(e => e.KitchenId == kitchenId);
        }

        if (query.PlanId is { } planId)
        {
            extras = extras.Where(e => e.PlanId == planId);
        }

        if (query.ProductionOrderId is { } orderId)
        {
            extras = extras.Where(e => e.ProductionOrderId == orderId);
        }

        if (query.MealId is { } mealId)
        {
            extras = extras.Where(e => e.MealId == mealId);
        }

        if (query.From is { } from)
        {
            DateTime start = OrganizationCalendar.LocalDayStartUtc(from);
            extras = extras.Where(e => e.RequestedAtUtc >= start);
        }

        if (query.To is { } to)
        {
            DateTime end = OrganizationCalendar.LocalDayStartUtc(to.AddDays(1));
            extras = extras.Where(e => e.RequestedAtUtc < end);
        }

        PagedList<ProductionExtra> page = await extras.OrderByDescending(e => e.RequestedAtUtc).ThenBy(e => e.Id)
            .ToPagedListAsync(query.Page, query.PageSize, ct);
        IReadOnlyList<ProductionExtraSummary> rows = await ExtraSummaries.BuildAsync(db, products, currentUser, page, ct);
        return Result.Success<IReadOnlyList<ProductionExtraSummary>>(new PagedList<ProductionExtraSummary>([.. rows], page.TotalCount));
    }
}

/// <summary>KX: the summary rows, names resolved in a fixed number of queries whatever the page size (no N+1).</summary>
internal static class ExtraSummaries
{
    public static async Task<IReadOnlyList<ProductionExtraSummary>> BuildAsync(
        KitchenDbContext db, IProductDirectory products, ICurrentUser currentUser, IReadOnlyList<ProductionExtra> extras, CancellationToken ct)
    {
        if (extras.Count == 0)
        {
            return [];
        }

        Guid[] kitchenIds = [.. extras.Select(e => e.KitchenId).Distinct()];
        Guid[] mealIds = [.. extras.Select(e => e.MealId).Distinct()];
        Guid[] orderIds = [.. extras.Select(e => e.ProductionOrderId).Distinct()];
        Dictionary<Guid, string> kitchens = await db.Kitchens.Where(k => kitchenIds.Contains(k.Id)).ToDictionaryAsync(k => k.Id, k => k.NameAr, ct);
        Dictionary<Guid, string> meals = await db.Meals.Where(m => mealIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.NameAr, ct);
        Dictionary<Guid, string> orderNumbers = await ProductionOrderNumbers.GetAsync(db, orderIds, ct);
        var productRefs = (await products.GetAsync([.. extras.Select(e => e.ProductId).Distinct()], ct)).ToDictionary(p => p.Id);
        bool approver = KitchenApprovalScope.IsApprover(currentUser);
        Guid? me = Guid.TryParse(currentUser.UserId, out Guid id) ? id : null;

        return
        [
            .. extras.Select(e => new ProductionExtraSummary(
                e.Id, e.Number, e.KitchenId, kitchens.GetValueOrDefault(e.KitchenId, string.Empty), e.PlanId, e.ProductionOrderId,
                orderNumbers.GetValueOrDefault(e.ProductionOrderId, string.Empty), e.MealId, meals.GetValueOrDefault(e.MealId, string.Empty),
                e.ProductId, productRefs.GetValueOrDefault(e.ProductId)?.NameAr ?? string.Empty, productRefs.GetValueOrDefault(e.ProductId)?.UnitNameAr,
                e.Kind.ToString(), e.Quantity, e.ReasonCategory.ToString(), e.ReasonText, e.Charge.ToString(),
                e.FromKitchenQty, e.FromStoreQty, e.ToPurchaseQty, e.EstimatedValue, e.ApprovalRequired, e.Status.ToString(),
                e.SourceStatus?.ToString(), e.RequestedByEmployeeId, e.RequestedAtUtc,
                approver && e.Status == ExtraStatus.PendingApproval && e.RequestedByEmployeeId != me)),
        ];
    }
}

/// <summary>Order numbers by id, for rows whose own scope was already applied (the extras the caller may see). An approver's
/// extras can be in kitchens they don't staff, so the number is read for exactly those ids - nothing else leaves.</summary>
internal static class ProductionOrderNumbers
{
#pragma warning disable AMS0002 // ids come from extras the caller already passed ApplyKitchenApprovalScope / the scope gate for; only numbers leave
    public static async Task<Dictionary<Guid, string>> GetAsync(KitchenDbContext db, IReadOnlyCollection<Guid> orderIds, CancellationToken ct) =>
        await db.ProductionOrders.Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Number, ct);
#pragma warning restore AMS0002
}

/// <summary>KX (plan §3.7): one extra with its history, links and progress - an approver may read any kitchen's (C1).</summary>
internal sealed class GetProductionExtraHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, IProductDirectory products, IEmployeeDirectory employees,
    IPurchaseOrderDirectory purchaseOrders)
    : IQueryHandler<GetProductionExtraQuery, ProductionExtraDetail>
{
    public async Task<Result<ProductionExtraDetail>> HandleAsync(GetProductionExtraQuery query, CancellationToken ct = default)
    {
        ProductionExtra? extra = await db.ProductionExtras.AsNoTracking().ApplyKitchenApprovalScope(kitchenContext, currentUser)
            .FirstOrDefaultAsync(e => e.Id == query.Id, ct);
        if (extra is null)
        {
            return Result.Failure<ProductionExtraDetail>(ExtraErrors.NotFound);
        }

        ProductionExtraSummary summary = (await ExtraSummaries.BuildAsync(db, products, currentUser, [extra], ct))[0];
        List<ProductionExtraStatusHistory> history = await db.ProductionExtraStatusHistory.Where(h => h.ExtraId == extra.Id).OrderBy(h => h.AtUtc).ThenBy(h => h.Id).ToListAsync(ct);

        var requestRows = await db.MaterialRequestLines.Where(l => l.ExtraId == extra.Id)
            .Join(db.MaterialRequests, l => l.RequestId, r => r.Id, (l, r) => new { r.Id, r.Number, r.Status, l.IssuedQty })
            .ToListAsync(ct);
        decimal issued = requestRows.Where(r => r.Status != MaterialRequestStatus.Cancelled).Sum(r => r.IssuedQty);
        var current = extra.MaterialRequestId is { } requestId ? requestRows.FirstOrDefault(r => r.Id == requestId) : null;

        PurchaseOrderRef? po = extra.PurchaseOrderId is { } poId ? (await purchaseOrders.GetAsync([poId], ct)).FirstOrDefault() : null;
        decimal received = po is null ? 0 : (await purchaseOrders.GetLinesAsync(po.Id, ct)).Where(l => l.ProductId == extra.ProductId).Sum(l => l.ReceivedQuantity);

        bool produced = await db.ProductionOrders.Where(o => o.Id == extra.ProductionOrderId).AnyAsync(o => o.Status == ProductionOrderStatus.Produced, ct);
        decimal consumed = produced && extra.ProductionOrderLineId is { } lineId
            ? await db.ProductionOrderLines.Where(l => l.Id == lineId).Select(l => l.ActualQty).FirstOrDefaultAsync(ct)
            : 0;

        Guid[] employeeIds = [.. history.Where(h => h.EmployeeId != null).Select(h => h.EmployeeId!.Value)
            .Append(extra.RequestedByEmployeeId).Concat(extra.DecidedByEmployeeId is { } d ? [d] : []).Distinct()];
        var names = (await employees.GetAsync(employeeIds, ct)).ToDictionary(e => e.Id, e => e.FullNameAr);

        return Result.Success(new ProductionExtraDetail(
            summary, extra.EstimatedUnitValue, extra.DecidedByEmployeeId,
            extra.DecidedByEmployeeId is { } decidedBy ? names.GetValueOrDefault(decidedBy) : null, extra.DecidedAtUtc, extra.DecisionNote,
            names.GetValueOrDefault(extra.RequestedByEmployeeId),
            current?.Id, current?.Number, current?.Status.ToString(), po?.Id, po?.Number, po?.Status, extra.ProductionOrderLineId,
            issued, received, consumed, issued + extra.FromKitchenQty,
            [.. history.Select(h => new ProductionExtraHistoryItem(
                h.FromStatus?.ToString(), h.ToStatus.ToString(), h.AtUtc, h.EmployeeId,
                h.EmployeeId is { } e ? names.GetValueOrDefault(e) : null, h.Note))]));
    }
}

internal sealed class GetProductionMealsValidator : AbstractValidator<GetProductionMealsQuery>
{
    public GetProductionMealsValidator() =>
        RuleFor(q => q).Must(q => q.PlanId.HasValue != q.ProductionOrderId.HasValue).WithMessage("حدد الخطة أو أمر الإنتاج (واحدًا فقط).");
}

/// <summary>KX (FR-017.2a): the meals of the current production - the plan's OPEN orders (or the one open order), one per
/// meal line. One meal → the web pre-selects it; several → the user must choose.</summary>
internal sealed class GetProductionMealsHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetProductionMealsQuery, IReadOnlyList<ProductionMealItem>>
{
    public async Task<Result<IReadOnlyList<ProductionMealItem>>> HandleAsync(GetProductionMealsQuery query, CancellationToken ct = default)
    {
        IQueryable<ProductionOrder> orders = db.ProductionOrders.AsNoTracking().ApplyKitchenScope(kitchenContext)
            .Where(o => o.Status != ProductionOrderStatus.Produced && o.Status != ProductionOrderStatus.Cancelled);
        orders = query.ProductionOrderId is { } orderId
            ? orders.Where(o => o.Id == orderId)
            : orders.Where(o => o.PlanLineId != null && db.ProductionPlanLines.Any(l => l.Id == o.PlanLineId && l.PlanId == query.PlanId));

        var rows = await orders.Join(db.Meals, o => o.MealId, m => m.Id, (o, m) => new { o.Id, o.Number, o.MealId, m.NameAr, o.Servings, o.Status })
            .OrderBy(x => x.Number).ThenBy(x => x.Id)
            .ToListAsync(ct);
        return Result.Success<IReadOnlyList<ProductionMealItem>>(
            [.. rows.Select(r => new ProductionMealItem(r.Id, r.Number, r.MealId, r.NameAr, r.Servings, r.Status.ToString()))]);
    }
}
