using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts.Funds;
using Inventory.Contracts;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Endpoints;
using Kitchen.Infrastructure.Seasons;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

/// <summary>KD-6: <c>GET /api/kitchen/fund?kitchenId&amp;seasonId</c> (Kitchen.Costing.View) - the Kitchen fund read through Finance's
/// <see cref="IKitchenFundReader"/>: balance, the kitchen's expenses still waiting, what the season spent. The kitchen must be in the
/// caller's scope (404); with no season named, the kitchen's Active season.</summary>
internal sealed class GetKitchenFundHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenFundReader funds)
    : IQueryHandler<GetKitchenFundQuery, KitchenFundSummary>
{
    public async Task<Result<KitchenFundSummary>> HandleAsync(GetKitchenFundQuery query, CancellationToken ct = default)
    {
        Result scope = await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, kitchenContext, query.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        Guid? seasonId = query.SeasonId ?? await SeasonGuard.ActiveSeasonIdAsync(db, query.KitchenId, ct);
        if (query.SeasonId is { } named && !await db.Seasons.ApplyKitchenScope(kitchenContext).AnyAsync(s => s.Id == named && s.KitchenId == query.KitchenId, ct))
        {
            return SeasonErrors.NotFound;
        }

        KitchenFundSnapshot? fund = await funds.GetAsync(query.KitchenId, seasonId, ct);
        return fund is null
            ? new KitchenFundSummary(false, null, null, false, 0, 0, 0, 0, 0, seasonId, 0, 0)
            : new KitchenFundSummary(
                true, fund.FundId, fund.FundNameAr, fund.IsActive, fund.AccountCount, fund.Balance, fund.PendingExpenses, fund.PendingCount,
                fund.NeedsReviewCount, seasonId, fund.SpentInSeason, fund.SpentCount);
    }
}

/// <summary>KD-6: <c>GET /api/kitchen/production-requests/{id}/timeline</c> (Production.View) - one list, oldest first, of what happened
/// to a request: its creation, its lines' status changes, the material requests and their transfers received, its purchase order
/// (created, kitchen-approved, sent, received), the purchase receipts, the runs, the Kitchen fund expenses made from those receipts,
/// and the cost sheet freezing. Amounts are null without Kitchen.Costing.View.</summary>
internal sealed class GetRequestTimelineHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IPurchaseOrderDirectory purchaseOrders, IKitchenFundReader funds, ICurrentUser currentUser)
    : IQueryHandler<GetRequestTimelineQuery, RequestTimeline>
{
    private const string PurchaseOrderSource = "PurchaseOrder";

    public async Task<Result<RequestTimeline>> HandleAsync(GetRequestTimelineQuery query, CancellationToken ct = default)
    {
        ProductionRequest? request = await db.ProductionRequests.ApplyKitchenScope(kitchenContext).AsNoTracking().FirstOrDefaultAsync(r => r.Id == query.RequestId, ct);
        if (request is null)
        {
            return ProductionRequestErrors.NotFound;
        }

        bool money = CostVisibility.Visible(currentUser);
        List<RequestTimelineEvent> events = [new(request.CreatedAtUtc, "RequestCreated", "أُنشئ الطلب", request.Number, request.Id, null, null, request.Notes)];

        var lines = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(l => l.RequestId == request.Id)
            .Select(l => new { l.Id, l.Number, l.NameAr, l.MealId }).ToListAsync(ct);
        var lineNumbers = lines.ToDictionary(l => l.Id, l => l.Number);
        List<Guid> lineMeals = [.. lines.Select(l => l.MealId).Distinct()];
        Dictionary<Guid, string> lineMealNames = await db.Meals.AsNoTracking().Where(m => lineMeals.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.NameAr, ct);
        var lineNames = lines.ToDictionary(l => l.Number, l => l.NameAr ?? lineMealNames.GetValueOrDefault(l.MealId), StringComparer.Ordinal);
        List<Guid> lineIds = [.. lineNumbers.Keys];

        var history = await db.ProductionLineStatusHistory.AsNoTracking().Where(h => lineIds.Contains(h.LineId))
            .Select(h => new { h.Id, h.LineId, h.ToStatus, h.Note, h.AtUtc }).ToListAsync(ct);
        events.AddRange(history.Select(h => new RequestTimelineEvent(
            h.AtUtc, "LineStatus", KitchenLabels.Line(h.ToStatus.ToString()), null, h.LineId, lineNumbers[h.LineId], null, h.Note)));

        var materialRequests = await db.MaterialRequests.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(m => m.LineId != null && lineIds.Contains(m.LineId.Value))
            .Select(m => new { m.Id, m.Number, m.LineId, m.SubmittedAtUtc, m.CreatedAtUtc, m.TransferDocumentNumber, m.PurchaseOrderId }).ToListAsync(ct);
        events.AddRange(materialRequests.Select(m => new RequestTimelineEvent(
            m.SubmittedAtUtc ?? m.CreatedAtUtc, "MaterialRequest", "طلب مواد", m.Number, m.Id, lineNumbers[m.LineId!.Value], null,
            m.TransferDocumentNumber is null ? null : $"تحويل {m.TransferDocumentNumber}")));

        var received = await db.LineMaterialMovements.AsNoTracking()
            .Where(m => lineIds.Contains(m.LineId) && m.Kind == LineMaterialKind.Received && m.InvDocumentId != null)
            .Select(m => new { m.InvDocumentId, m.InvDocumentNumber, m.SourceType, m.Value, m.AtUtc }).ToListAsync(ct);
        foreach (var doc in received.GroupBy(m => (m.InvDocumentId, m.SourceType == PurchaseOrderSource)))
        {
            bool purchase = doc.Key.Item2;
            events.Add(new RequestTimelineEvent(
                doc.Min(m => m.AtUtc), purchase ? "PurchaseReceipt" : "TransferReceived", purchase ? "استلام أمر الشراء" : "استلام التحويل",
                doc.First().InvDocumentNumber, doc.Key.InvDocumentId, null, money ? Math.Round(doc.Sum(m => m.Value), 2) : null, null));
        }

        List<Guid> poIds = [.. materialRequests.Where(m => m.PurchaseOrderId != null).Select(m => m.PurchaseOrderId!.Value).Distinct()];
        foreach (PurchaseOrderRef po in await purchaseOrders.GetAsync(poIds, ct))
        {
            if (po.CreatedAtUtc is { } created)
            {
                events.Add(new(created, "PurchaseOrderCreated", "أُنشئ أمر الشراء", po.Number, po.Id, null, null, null));
            }

            if (po.KitchenApprovedAtUtc is { } approved)
            {
                events.Add(new(approved, "PurchaseOrderKitchenApproved", "اعتمد المطبخ أمر الشراء", po.Number, po.Id, null, null, null));
            }

            if (po.SentAtUtc is { } sent)
            {
                events.Add(new(sent, "PurchaseOrderSent", "اعتمدت المالية أمر الشراء", po.Number, po.Id, null, null, null));
            }

            if (po.ReceivedAtUtc is { } done)
            {
                events.Add(new(done, "PurchaseOrderReceived", "اكتمل استلام أمر الشراء", po.Number, po.Id, null, null, null));
            }
        }

        var runs = await db.ProductionRuns.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(r => lineIds.Contains(r.LineId))
            .Select(r => new { r.Id, r.Number, r.LineId, r.EndAtUtc, r.Servings, r.Cost, r.SiDocumentNumber, r.Status }).ToListAsync(ct);
        events.AddRange(runs.Select(r => new RequestTimelineEvent(
            r.EndAtUtc, "Run", $"تشغيلة {r.Servings} وجبة", r.Number, r.Id, lineNumbers[r.LineId], money ? r.Cost : null,
            r.SiDocumentNumber is null ? null : $"صرف {r.SiDocumentNumber}")));

        List<Guid> receiptIds = [.. received.Where(m => m.SourceType == PurchaseOrderSource).Select(m => m.InvDocumentId!.Value).Distinct()];
        foreach (KitchenExpenseRef expense in await funds.GetByReceiptsAsync(receiptIds, ct))
        {
            string? note = expense.NeedsReview ? "تحتاج مراجعة" : expense.Reversed ? "عُكس المصروف" : null;
            events.Add(new(expense.CreatedAtUtc, "Expense", "مصروف من صندوق المطبخ", expense.Number, expense.Id, null, money ? expense.Amount : null, note));
            if (expense.ApprovedAtUtc is { } approvedAt)
            {
                events.Add(new(approvedAt, "ExpenseApproved", "اعتُمد المصروف", expense.Number, expense.Id, null, money ? expense.Amount : null, null));
            }
        }

        DateTime? frozen = await db.ProductionRequestCostSheets.AsNoTracking().Where(s => s.RequestId == request.Id).Select(s => (DateTime?)s.FrozenAtUtc).FirstOrDefaultAsync(ct);
        if (frozen is { } frozenAt)
        {
            events.Add(new(frozenAt, "CostSheetFrozen", "ثُبّتت ورقة التكلفة", request.Number, request.Id, null, null, null));
        }

        return new RequestTimeline(request.Id, request.Number,
            [.. events.OrderBy(e => e.AtUtc).ThenBy(e => e.Kind == "RequestCreated" ? 0 : 1).ThenBy(e => e.Number, StringComparer.Ordinal)
                .Select(e => e.LineNumber is { } n ? e with { LineNameAr = lineNames.GetValueOrDefault(n) } : e)], request.NameAr);
    }
}
