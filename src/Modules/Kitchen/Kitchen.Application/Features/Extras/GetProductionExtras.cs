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
using Kitchen.Infrastructure.Endpoints;
using Kitchen.Infrastructure.Extras;
using Kitchen.Infrastructure.Production;
using Kitchen.Infrastructure.Seasons;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Extras;

internal sealed class GetProductionExtrasValidator : AbstractValidator<GetProductionExtrasQuery>
{
    public GetProductionExtrasValidator()
    {
        RuleFor(q => q.Status).Must(s => s is null or "open" or "all" or "needsAction" || EnumInput.TryParseDefined<ExtraStatus>(s, out _))
            .WithMessage("الحالة غير صحيحة.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithMessage("تاريخ البداية بعد تاريخ النهاية.");
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
    }
}

/// <summary>KX (plan §3.7): the extras list - an approver sees every kitchen (C1), everyone else their kitchens. Ordered
/// newest first, ending on the id (a unique key, RV6). KXF-5 (W2): <c>status=needsAction</c> is the badge's own definition
/// (<see cref="ExtraNeedsAction"/>, staff kitchen scope on top of the approval scope), so its total equals
/// <c>badge.needsAction</c> for every caller.</summary>
internal sealed class GetProductionExtrasHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, IProductDirectory products, IEmployeeDirectory employees)
    : IQueryHandler<GetProductionExtrasQuery, IReadOnlyList<ProductionExtraSummary>>
{
    public async Task<Result<IReadOnlyList<ProductionExtraSummary>>> HandleAsync(GetProductionExtrasQuery query, CancellationToken ct = default)
    {
        IQueryable<ProductionExtra> extras = db.ProductionExtras.AsNoTracking().ApplyKitchenApprovalScope(kitchenContext, currentUser);
        extras = query.Status switch
        {
            null or "open" => extras.Where(e => e.Status == ExtraStatus.PendingApproval || e.Status == ExtraStatus.Approved),
            "all" => extras,
            "needsAction" => ExtraNeedsAction.Apply(extras, kitchenContext),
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
        IReadOnlyList<ProductionExtraSummary> rows = await ExtraSummaries.BuildAsync(db, products, employees, currentUser, page, ct);
        return Result.Success<IReadOnlyList<ProductionExtraSummary>>(new PagedList<ProductionExtraSummary>([.. rows], page.TotalCount));
    }
}

/// <summary>KX (plan §3.5, D2) + KXF-3 (H3): who sees an extra's value on the extras endpoints (list, the approver inbox,
/// detail) - <c>Kitchen.Costing.View</c> as everywhere else, OR <c>Kitchen.Extras.Approve</c>: an approver decides on the
/// value (X-D2/X-D3), so it must see it. Local to the extras reads on purpose - <c>CostVisibility</c> and every other money
/// read are unchanged, and the FinanceManager is not granted <c>Costing.View</c>. The Cook (neither) sees no value.</summary>
internal static class ExtraMoney
{
    public static bool Visible(ICurrentUser currentUser) =>
        currentUser.HasPermission(KitchenPermissions.Costing.View) || KitchenApprovalScope.IsApprover(currentUser);
}

/// <summary>KX: the summary rows, names resolved in a fixed number of queries whatever the page size (no N+1). KXF-5 (W9):
/// the requester's name too, one directory read for the page's distinct requesters - the extras' readers (the approver
/// included) hold no employee lookup of their own.</summary>
internal static class ExtraSummaries
{
    public static async Task<IReadOnlyList<ProductionExtraSummary>> BuildAsync(
        KitchenDbContext db, IProductDirectory products, IEmployeeDirectory employees, ICurrentUser currentUser,
        IReadOnlyList<ProductionExtra> extras, CancellationToken ct)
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
        var requesters = (await employees.GetAsync([.. extras.Select(e => e.RequestedByEmployeeId).Distinct()], ct))
            .ToDictionary(e => e.Id, e => e.FullNameAr);
        bool approver = KitchenApprovalScope.IsApprover(currentUser);
        bool money = ExtraMoney.Visible(currentUser);
        Guid? me = Guid.TryParse(currentUser.UserId, out Guid id) ? id : null;

        return
        [
            .. extras.Select(e => new ProductionExtraSummary(
                e.Id, e.Number, e.KitchenId, kitchens.GetValueOrDefault(e.KitchenId, string.Empty), e.PlanId, e.ProductionOrderId,
                orderNumbers.GetValueOrDefault(e.ProductionOrderId, string.Empty), e.MealId, meals.GetValueOrDefault(e.MealId, string.Empty),
                e.ProductId, productRefs.GetValueOrDefault(e.ProductId)?.NameAr ?? string.Empty, productRefs.GetValueOrDefault(e.ProductId)?.UnitNameAr,
                e.Kind.ToString(), e.Quantity, e.ReasonCategory.ToString(), e.ReasonText, e.Charge.ToString(),
                e.FromKitchenQty, e.FromStoreQty, e.ToPurchaseQty, money ? e.EstimatedValue : null, e.ApprovalRequired, e.Status.ToString(),
                e.SourceStatus?.ToString(), e.RequestedByEmployeeId, e.RequestedAtUtc,
                approver && e.Status == ExtraStatus.PendingApproval && e.RequestedByEmployeeId != me,
                requesters.GetValueOrDefault(e.RequestedByEmployeeId), e.SourceResolvedAtUtc)),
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

        ProductionExtraSummary summary = (await ExtraSummaries.BuildAsync(db, products, employees, currentUser, [extra], ct))[0];
        List<ProductionExtraStatusHistory> history = await db.ProductionExtraStatusHistory.Where(h => h.ExtraId == extra.Id).OrderBy(h => h.AtUtc).ThenBy(h => h.Id).ToListAsync(ct);

        // KXF-1: what the extra's requests hold comes from the requests (any status for issued, F3); MaterialRequestId is
        // shown as "the approval request" only. The PO is the extra's own, or - once a cancel cleared the pointer - the one
        // its purchase-side requests were raised for.
        ExtraRequests.Outstanding outstanding = await ExtraRequests.OutstandingAsync(db, extra.Id, ct);
        decimal issued = outstanding.Issued;
        ExtraRequests.RequestRow? current = extra.MaterialRequestId is { } requestId ? outstanding.Store.Rows.FirstOrDefault(r => r.RequestId == requestId) : null;

        Guid? poId = extra.PurchaseOrderId ?? (outstanding.PurchaseOrderIds.Count > 0 ? outstanding.PurchaseOrderIds[0] : null);
        PurchaseOrderRef? po = poId is { } purchaseOrderId ? (await purchaseOrders.GetAsync([purchaseOrderId], ct)).FirstOrDefault() : null;
        decimal received = po is null ? 0 : (await purchaseOrders.GetLinesAsync(po.Id, ct)).Where(l => l.ProductId == extra.ProductId).Sum(l => l.ReceivedQuantity);
        decimal surplus = Math.Max(0, received - outstanding.Purchase.Committed);

        bool produced = await db.ProductionOrders.Where(o => o.Id == extra.ProductionOrderId).AnyAsync(o => o.Status == ProductionOrderStatus.Produced, ct);
        decimal consumed = produced && extra.ProductionOrderLineId is { } lineId
            ? await db.ProductionOrderLines.Where(l => l.Id == lineId).Select(l => l.ActualQty).FirstOrDefaultAsync(ct)
            : 0;

        Guid[] employeeIds = [.. history.Where(h => h.EmployeeId != null).Select(h => h.EmployeeId!.Value)
            .Append(extra.RequestedByEmployeeId).Concat(extra.DecidedByEmployeeId is { } d ? [d] : []).Distinct()];
        var names = (await employees.GetAsync(employeeIds, ct)).ToDictionary(e => e.Id, e => e.FullNameAr);

        return Result.Success(new ProductionExtraDetail(
            summary, ExtraMoney.Visible(currentUser) ? extra.EstimatedUnitValue : null, extra.DecidedByEmployeeId,
            extra.DecidedByEmployeeId is { } decidedBy ? names.GetValueOrDefault(decidedBy) : null, extra.DecidedAtUtc, extra.DecisionNote,
            names.GetValueOrDefault(extra.RequestedByEmployeeId),
            current?.RequestId, current?.Number, current?.Status.ToString(), po?.Id, po?.Number, po?.Status, extra.ProductionOrderLineId,
            issued, received, consumed, issued + extra.FromKitchenQty,
            [.. history.Select(h => new ProductionExtraHistoryItem(
                h.FromStatus?.ToString(), h.ToStatus.ToString(), h.AtUtc, h.EmployeeId,
                h.EmployeeId is { } e ? names.GetValueOrDefault(e) : null, KitchenSystemNotes.ExtraNote(h.Note)))], surplus));
    }
}
