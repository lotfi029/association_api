using System.Collections.Concurrent;
using Inventory.Contracts;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Production;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kitchen.Infrastructure;

/// <summary>
/// KW-A (K5), reworked by SE-A2 (F2). Moves released production orders between AwaitingMaterials, Ready and
/// MaterialsRejected as their materials arrive, are rejected, or a request is closed short. One place, called
/// from every handler that can change readiness: <c>ReceiveKitchenDelivery</c>, <c>CloseMaterialRequest</c>,
/// <c>RejectMaterialRequest</c>, <c>MaterialsIssuedToKitchenHandler</c>, the release, re-request, the top-up
/// (<c>PurchaseOrderReceivedHandler</c>) and its manual fallback.
/// <para>
/// <b>Location.</b> Infrastructure, beside <c>KitchenStockEngine</c>: the inbox handlers live here, and
/// <c>Kitchen.Application.csproj</c> references <c>Kitchen.Infrastructure.csproj</c> - never the reverse.
/// </para>
/// <para>
/// <b>Flush first.</b> Both entry points call <c>SaveChangesAsync</c> before reading, so the caller's pending
/// changes are visible. Every caller runs inside <c>DomainEventDispatchDecorator</c> or
/// <c>InboxDedupeDecorator</c>'s own transaction, so the flush commits nothing on its own (R4, KW-A).
/// </para>
/// <para>
/// <b>Readiness (SE-A2 F2).</b> An AwaitingMaterials order is a candidate when <b>all</b> its active
/// <see cref="ProductionOrderRequest"/> links point at Issued or Closed requests with no Pending delivery,
/// <b>and</b> its purchase order (if any) is no longer open (Draft/Sent/PartiallyReceived, read through
/// <see cref="IPurchaseOrderDirectory"/>). An active link to a Rejected <b>or Cancelled</b> request (FIX-1 A3) makes the
/// order MaterialsRejected (a re-request supersedes that link). Candidates are grouped <b>per plan</b>, oldest
/// plan first (<c>CreatedAtUtc</c>, then id), manual orders last; a group becomes Ready together when kitchen
/// stock covers it (C4).
/// </para>
/// <para>
/// <b>"Stock covers" (R1).</b> Free stock from <see cref="KitchenFreeStock"/> (FIX-1 A4 - the one rule: not expired as of
/// max(today, the plan date) - FIX-4 M2 - minus the Ready orders outside the group), compared per product with the group's summed <c>ActualQty</c>. A
/// group made Ready earlier in the pass is reserved for later groups (in memory - it is not saved yet). S1: nothing is
/// ever demoted from Ready here.
/// </para>
/// <para>
/// <b>Lock (FIX-1 C7).</b> <see cref="RefreshForKitchenAsync"/> takes <see cref="KitchenReadinessLock"/> first (before the
/// flush), so two concurrent passes for one kitchen serialise and can never both reserve the same stock. FIX-6 (n2, W2): every
/// handler that calls a refresh (or <c>PlanCompletion</c>) takes the same lock as its first write, and so does Produce -
/// <c>scripts/kproof/check-readiness-lock.mjs</c> checks it.
/// </para>
/// <para>
/// <b>Lot expiring before the plan (FIX-6 n6).</b> Inventory picks the lots it sends earliest-expiry-first as of today, so a
/// future plan can receive a lot that expires before its date; that lot doesn't count (M2) and the group stays
/// AwaitingMaterials. When a plan group isn't covered, each such lot is logged as a warning - once per (order, lot) per
/// process, for 24 h - and nothing else changes.
/// </para>
/// <para>
/// <b>AMS0002-exempt, per-method</b>: reads kitchen-scoped sets with no scope gate - every caller has already
/// passed its own kitchen scope check (or is a system-authored inbox handler / Inventory's org-wide reject), the
/// same shape as <c>KitchenStockEngine</c>. Kitchen's non-handler-helper list in CLAUDE.md names this class.
/// </para>
/// </summary>
internal static partial class ProductionReadinessService
{
    private static readonly string[] OpenPurchaseOrderStatuses = ["Draft", "Sent", "PartiallyReceived"];
    private static readonly TimeSpan WarnedFor = TimeSpan.FromHours(24);
    private static readonly ConcurrentDictionary<(Guid OrderId, Guid SourceBatchId, Guid WarehouseId), DateTimeOffset> Warned = new();

    /// <summary>The request's own outcome: Rejected or Cancelled (FIX-1 A3) → the AwaitingMaterials orders actively linked
    /// to it become MaterialsRejected; Issued or Closed → the kitchen pass decides Ready.</summary>
#pragma warning disable AMS0002 // readiness helper - every caller already scope-checked or is system-authored; see class doc comment
    public static async Task RefreshForRequestAsync(
        KitchenDbContext db, IPurchaseOrderDirectory purchaseOrders, Guid requestId, DateOnly today, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);

        MaterialRequest? request = await db.MaterialRequests.FirstOrDefaultAsync(r => r.Id == requestId, ct);
        if (request is null)
        {
            return;
        }

        if (request.Status is MaterialRequestStatus.Rejected or MaterialRequestStatus.Cancelled)
        {
            IQueryable<Guid> linked = db.ProductionOrderRequests
                .Where(l => l.MaterialRequestId == requestId && l.IsActive)
                .Select(l => l.ProductionOrderId);
            List<ProductionOrder> waiting = await db.ProductionOrders
                .Where(o => linked.Contains(o.Id) && o.Status == ProductionOrderStatus.AwaitingMaterials)
                .ToListAsync(ct);
            foreach (ProductionOrder order in waiting)
            {
                order.MarkMaterialsRejected();
            }

            return;
        }

        if (request.Status is MaterialRequestStatus.Issued or MaterialRequestStatus.Closed)
        {
            await RefreshForKitchenAsync(db, purchaseOrders, request.KitchenId, today, ct);
        }
    }
#pragma warning restore AMS0002

    /// <summary>Every plan group among the kitchen's AwaitingMaterials orders, in C4's order.</summary>
#pragma warning disable AMS0002 // readiness helper - every caller already scope-checked or is system-authored; see class doc comment
    public static async Task RefreshForKitchenAsync(
        KitchenDbContext db, IPurchaseOrderDirectory purchaseOrders, Guid kitchenId, DateOnly today, CancellationToken ct)
    {
        await KitchenReadinessLock.AcquireAsync(db, kitchenId, ct);
        await db.SaveChangesAsync(ct);

        List<ProductionOrder> orders = await db.ProductionOrders
            .Where(o => o.KitchenId == kitchenId
                && (o.Status == ProductionOrderStatus.AwaitingMaterials || o.Status == ProductionOrderStatus.Ready))
            .ToListAsync(ct);
        List<ProductionOrder> waitingAll = [.. orders.Where(o => o.Status == ProductionOrderStatus.AwaitingMaterials)];
        if (waitingAll.Count == 0)
        {
            return;
        }

        Guid[] waitingIds = [.. waitingAll.Select(o => o.Id)];
        var links = await db.ProductionOrderRequests
            .Where(l => waitingIds.Contains(l.ProductionOrderId) && l.IsActive)
            .Select(l => new { l.ProductionOrderId, l.MaterialRequestId })
            .ToListAsync(ct);
        Guid[] requestIds = [.. links.Select(l => l.MaterialRequestId).Distinct()];
        Dictionary<Guid, MaterialRequestStatus> requestStatus = await db.MaterialRequests
            .Where(r => requestIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => r.Status, ct);
        HashSet<Guid> requestsWithPendingDelivery = [.. await db.KitchenDeliveries
            .Where(d => d.RequestId != null && requestIds.Contains(d.RequestId.Value) && d.Status == KitchenDeliveryStatus.Pending)
            .Select(d => d.RequestId!.Value)
            .Distinct()
            .ToListAsync(ct)];
        ILookup<Guid, Guid> linksByOrder = links.ToLookup(l => l.ProductionOrderId, l => l.MaterialRequestId);

        // KX (X-D12): an approved extra's purchase order is waited on like the order's own - the order never takes it into
        // its single PurchaseOrderId (that stays for the plan's PO).
        ILookup<Guid, Guid> extraPurchaseOrders = (await db.ProductionExtras
                .Where(e => waitingIds.Contains(e.ProductionOrderId) && e.Status == ExtraStatus.Approved && e.PurchaseOrderId != null)
                .Select(e => new { e.ProductionOrderId, PurchaseOrderId = e.PurchaseOrderId!.Value })
                .ToListAsync(ct))
            .ToLookup(e => e.ProductionOrderId, e => e.PurchaseOrderId);
        Guid[] purchaseOrderIds = [.. waitingAll.Where(o => o.PurchaseOrderId is not null).Select(o => o.PurchaseOrderId!.Value)
            .Concat(extraPurchaseOrders.SelectMany(g => g)).Distinct()];
        HashSet<Guid> openPurchaseOrders = purchaseOrderIds.Length == 0
            ? []
            : [.. (await purchaseOrders.GetAsync(purchaseOrderIds, ct)).Where(p => OpenPurchaseOrderStatuses.Contains(p.Status)).Select(p => p.Id)];

        List<ProductionOrder> waiting = [];
        foreach (ProductionOrder order in waitingAll)
        {
            if (linksByOrder[order.Id].Any(r => requestStatus.GetValueOrDefault(r) is MaterialRequestStatus.Rejected or MaterialRequestStatus.Cancelled))
            {
                order.MarkMaterialsRejected();
                continue;
            }

            bool materialsIn = linksByOrder[order.Id].All(r =>
                requestStatus.GetValueOrDefault(r) is MaterialRequestStatus.Issued or MaterialRequestStatus.Closed
                && !requestsWithPendingDelivery.Contains(r));
            bool purchaseOpen = order.PurchaseOrderId is { } po && openPurchaseOrders.Contains(po)
                || extraPurchaseOrders[order.Id].Any(openPurchaseOrders.Contains);
            if (materialsIn && !purchaseOpen)
            {
                waiting.Add(order);
            }
        }

        if (waiting.Count == 0)
        {
            return;
        }

        Guid[] orderIds = [.. orders.Select(o => o.Id)];
        var linesByOrder = (await db.ProductionOrderLines
                .Where(l => orderIds.Contains(l.OrderId))
                .ToListAsync(ct))
            .GroupBy(l => l.OrderId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // C4 group order: per plan, oldest plan first; manual orders (no plan line) last.
        Guid[] planLineIds = [.. waiting.Where(o => o.PlanLineId is not null).Select(o => o.PlanLineId!.Value).Distinct()];
        var planOfLine = await db.ProductionPlanLines
            .Where(l => planLineIds.Contains(l.Id))
            .Join(db.ProductionPlans, l => l.PlanId, p => p.Id, (l, p) => new { LineId = l.Id, PlanId = p.Id, p.CreatedAtUtc, p.PlanDate })
            .ToListAsync(ct);
        var planByLine = planOfLine.ToDictionary(x => x.LineId, x => x.PlanId);
        var planDates = planOfLine.GroupBy(x => x.PlanId).ToDictionary(g => g.Key, g => g.First().PlanDate);
        List<Guid?> groupOrder =
        [
            .. planOfLine.GroupBy(x => x.PlanId).Select(g => g.First()).OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.PlanId).Select(x => (Guid?)x.PlanId),
            null,
        ];

        List<ProductionOrder> madeReady = [];
        foreach (Guid? planId in groupOrder)
        {
            List<ProductionOrder> group = [.. waiting.Where(o =>
                (o.PlanLineId is { } line && planByLine.TryGetValue(line, out Guid p) ? p : (Guid?)null) == planId)];
            if (group.Count == 0)
            {
                continue;
            }

            // FIX-4 (M2): a plan group is checked on max(today, its plan date); the manual group on today.
            DateOnly asOf = KitchenFreeStock.AsOfFor(today, planId is { } pid ? planDates[pid] : (DateOnly?)null);
            KitchenFreeStockSnapshot free = await KitchenFreeStock.ReadAsync(db, kitchenId, [.. group.Select(o => o.Id)], asOf, ct);
            if (!StockCovers(group, madeReady, linesByOrder, free))
            {
                if (planId is { } plan && asOf > today)
                {
                    await WarnLotsExpiringBeforePlanAsync(db, kitchenId, plan, asOf, today, group, linesByOrder, ct);
                }

                continue;
            }

            foreach (ProductionOrder order in group)
            {
                order.MarkReady();
                madeReady.Add(order);
            }
        }
    }
#pragma warning restore AMS0002

    /// <summary>FIX-6 (n6): the kitchen's lots of the group's products that are in date today but expire before the plan
    /// date - logged, never acted on. Deduplicated per (order, lot) for 24 h in this process (W7).</summary>
#pragma warning disable AMS0002 // readiness helper - called only from RefreshForKitchenAsync, for the one kitchen its caller scope-checked; see class doc comment
    private static async Task WarnLotsExpiringBeforePlanAsync(
        KitchenDbContext db, Guid kitchenId, Guid planId, DateOnly planDate, DateOnly today, List<ProductionOrder> group,
        Dictionary<Guid, List<ProductionOrderLine>> linesByOrder, CancellationToken ct)
    {
        Guid[] productIds = [.. group.SelectMany(o => linesByOrder.GetValueOrDefault(o.Id) ?? []).Select(l => l.ProductId).Distinct()];
        if (productIds.Length == 0)
        {
            return;
        }

        var lots = await db.KitchenStock.AsNoTracking()
            .Where(s => s.KitchenId == kitchenId && productIds.Contains(s.ProductId) && s.Quantity > 0
                && s.ExpiryDate != null && s.ExpiryDate >= today && s.ExpiryDate < planDate)
            .Select(s => new { s.SourceBatchId, s.WarehouseId, s.ProductId, s.BatchNumber, s.ExpiryDate, s.Quantity })
            .ToListAsync(ct);
        if (lots.Count == 0)
        {
            return;
        }

        // The application's own logger and clock (the ones EF was built with), so the warning reaches the host's log.
        IServiceProvider? app = db.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()?.ApplicationServiceProvider;
        ILogger logger = (app?.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance).CreateLogger(typeof(ProductionReadinessService).FullName!);
        DateTimeOffset now = (app?.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow();
        foreach (ProductionOrder order in group)
        {
            HashSet<Guid> orderProducts = [.. (linesByOrder.GetValueOrDefault(order.Id) ?? []).Select(l => l.ProductId)];
            foreach (var lot in lots.Where(l => orderProducts.Contains(l.ProductId)))
            {
                (Guid, Guid, Guid) key = (order.Id, lot.SourceBatchId, lot.WarehouseId);
                if (Warned.TryGetValue(key, out DateTimeOffset at) && now - at < WarnedFor)
                {
                    continue;
                }

                Warned[key] = now;
                LogLotExpiresBeforePlan(logger, order.Number, planId, planDate, lot.ProductId, lot.BatchNumber, lot.ExpiryDate!.Value, lot.Quantity, kitchenId);
            }
        }

        if (Warned.Count > 10_000)
        {
            foreach (KeyValuePair<(Guid OrderId, Guid SourceBatchId, Guid WarehouseId), DateTimeOffset> old in Warned.Where(w => now - w.Value >= WarnedFor))
            {
                Warned.TryRemove(old.Key, out _);
            }
        }
    }
#pragma warning restore AMS0002

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Readiness: order {OrderNumber} (plan {PlanId}, plan date {PlanDate}) waits on product {ProductId}, but the kitchen's lot {BatchNumber} (expiry {ExpiryDate}, qty {Quantity}, kitchen {KitchenId}) expires before the plan date and doesn't count - a lot expiring before the plan date (دفعة تنتهي قبل تاريخ الخطة); re-request or issue a later lot.")]
    private static partial void LogLotExpiresBeforePlan(
        ILogger logger, string orderNumber, Guid planId, DateOnly planDate, Guid productId, string? batchNumber, DateOnly expiryDate, decimal quantity, Guid kitchenId);

    /// <summary>The one "stock covers" definition (R1): the kitchen's free stock (<see cref="KitchenFreeStock"/> - stock
    /// net of the saved Ready orders outside the group) minus the groups made Ready earlier in this pass (not saved yet),
    /// per product, against the group's own summed need.</summary>
    private static bool StockCovers(
        List<ProductionOrder> group, List<ProductionOrder> madeReady, Dictionary<Guid, List<ProductionOrderLine>> linesByOrder,
        KitchenFreeStockSnapshot freeStock)
    {
        Dictionary<Guid, decimal> reservedInPass = Sum(madeReady, linesByOrder);
        Dictionary<Guid, decimal> need = Sum(group, linesByOrder);

        foreach ((Guid productId, decimal qty) in need)
        {
            decimal free = freeStock.Free(productId) - reservedInPass.GetValueOrDefault(productId);
            if (free < qty)
            {
                return false;
            }
        }

        return true;
    }

    private static Dictionary<Guid, decimal> Sum(IEnumerable<ProductionOrder> orders, Dictionary<Guid, List<ProductionOrderLine>> linesByOrder)
    {
        Dictionary<Guid, decimal> totals = [];
        foreach (ProductionOrder order in orders)
        {
            if (!linesByOrder.TryGetValue(order.Id, out List<ProductionOrderLine>? lines))
            {
                continue;
            }

            foreach (ProductionOrderLine line in lines)
            {
                totals[line.ProductId] = totals.TryGetValue(line.ProductId, out decimal existing) ? existing + line.ActualQty : line.ActualQty;
            }
        }

        return totals;
    }
}
