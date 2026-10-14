using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Reports;

public sealed record KitchenStockReportRow(
    Guid KitchenId, Guid ProductId, Guid SourceBatchId, Guid WarehouseId, decimal Quantity, string? BatchNumber, DateOnly? ExpiryDate, bool IsExpired);

public sealed record KitchenStockReportPage(IReadOnlyList<KitchenStockReportRow> Items, int TotalCount);

public sealed record GetKitchenStockReportQuery(Guid? KitchenId, Guid? ProductId, int Page, int PageSize, bool Export) : IQuery<KitchenStockReportPage>;

public sealed record ConsumptionReportRow(Guid KitchenId, Guid ProductId, decimal TotalConsumed);

public sealed record ConsumptionReportPage(IReadOnlyList<ConsumptionReportRow> Items, int TotalCount);

public sealed record GetConsumptionReportQuery(
    Guid? KitchenId, Guid? ProductId, DateOnly? FromDate, DateOnly? ToDate, int Page, int PageSize, bool Export) : IQuery<ConsumptionReportPage>;

public sealed record ProductionCostReportRow(
    Guid OrderId, string Number, Guid KitchenId, Guid MealId, DateOnly? ProductionDate, int Servings, decimal? TotalCost, decimal ValuedQty, decimal UnvaluedQty);

public sealed record ProductionCostReportPage(IReadOnlyList<ProductionCostReportRow> Items, int TotalCount);

public sealed record GetProductionCostReportQuery(
    Guid? KitchenId, Guid? MealId, DateOnly? FromDate, DateOnly? ToDate, int Page, int PageSize, bool Export) : IQuery<ProductionCostReportPage>;

public sealed record MealDistributionReportRow(
    Guid DistributionId, string Number, Guid KitchenId, DateOnly Date, string Mode, Guid MealId, int Qty, Guid? BeneficiaryId);

public sealed record MealDistributionReportPage(IReadOnlyList<MealDistributionReportRow> Items, int TotalCount);

public sealed record GetMealDistributionReportQuery(
    Guid? KitchenId, string? Mode, Guid? BeneficiaryId, DateOnly? FromDate, DateOnly? ToDate, int Page, int PageSize, bool Export)
    : IQuery<MealDistributionReportPage>;

public sealed record MaterialWasteReportRow(Guid WriteOffId, string Number, Guid KitchenId, Guid ProductId, Guid SourceBatchId, decimal Quantity, string Reason);

public sealed record MaterialWasteReportPage(IReadOnlyList<MaterialWasteReportRow> Items, int TotalCount);

public sealed record GetMaterialWasteReportQuery(Guid? KitchenId, DateOnly? FromDate, DateOnly? ToDate, int Page, int PageSize, bool Export)
    : IQuery<MaterialWasteReportPage>;

public sealed record MealWasteReportRow(Guid Id, string Number, Guid KitchenId, Guid MealBatchId, decimal Quantity, string Reason, Guid? EmployeeId);

public sealed record MealWasteReportPage(IReadOnlyList<MealWasteReportRow> Items, int TotalCount);

public sealed record GetMealWasteReportQuery(Guid? KitchenId, DateOnly? FromDate, DateOnly? ToDate, int Page, int PageSize, bool Export)
    : IQuery<MealWasteReportPage>;

public sealed record RequestFulfilmentReportRow(Guid RequestId, string Number, Guid KitchenId, Guid ProductId, decimal RequestedQty, decimal IssuedQty, string Status);

public sealed record RequestFulfilmentReportPage(IReadOnlyList<RequestFulfilmentReportRow> Items, int TotalCount);

public sealed record GetRequestFulfilmentReportQuery(Guid? KitchenId, DateOnly? FromDate, DateOnly? ToDate, int Page, int PageSize, bool Export)
    : IQuery<RequestFulfilmentReportPage>;

public sealed record PlannedVsProducedReportRow(
    Guid PlanId, string PlanNumber, Guid PlanLineId, Guid MealId, int PlannedServings, Guid? OrderId, int? ActualServings, decimal? ProducedQty, string? OrderStatus);

public sealed record PlannedVsProducedReportPage(IReadOnlyList<PlannedVsProducedReportRow> Items, int TotalCount);

public sealed record GetPlannedVsProducedReportQuery(Guid? KitchenId, int Page, int PageSize, bool Export) : IQuery<PlannedVsProducedReportPage>;

public sealed record MaterialReturnReportRow(
    Guid ReturnId, string Number, Guid KitchenId, Guid ProductId, Guid SourceBatchId, Guid WarehouseId, decimal Quantity, string Status);

public sealed record MaterialReturnReportPage(IReadOnlyList<MaterialReturnReportRow> Items, int TotalCount);

public sealed record GetMaterialReturnReportQuery(Guid? KitchenId, DateOnly? FromDate, DateOnly? ToDate, int Page, int PageSize, bool Export)
    : IQuery<MaterialReturnReportPage>;

/// <summary>K10/R7. Every count kitchen-scoped except none - this module has no org-wide-by-design
/// exemption the way Inventory's own dashboard needs one for `NeedsDueThisPeriod` (a Need carries
/// no kitchen of its own; nothing here has that shape).</summary>
public sealed record KitchenDashboard(
    int PendingDeliveries, int MealsExpiringSoon, int ExpiredMealsNotWrittenOff, int OpenRequests, int ExpiredRawMaterialLots,
    IReadOnlyList<ExpiredMaterialQty> ExpiredRawMaterials, int ProductionOrdersReady = 0, int ProductionOrdersAwaitingMaterials = 0,
    int ExtrasPendingApproval = 0, int ExtrasPurchaseCancelled = 0, IReadOnlyList<ExtraActionItem>? ExtrasNeedingAction = null);

/// <summary>KX (C5): an approved extra whose purchase order was cancelled - the kitchen cancels or reduces it (the
/// dashboard's "needs action" list, oldest first, at most 20).</summary>
public sealed record ExtraActionItem(Guid Id, string Number, Guid ProductionOrderId, string ProductionOrderNumber, string SourceStatus);

/// <summary>KX: the nav badge - the extras waiting on the caller. <see cref="PendingApproval"/> counts PendingApproval
/// extras the caller may decide (approver: every kitchen, C1), zero without <c>Kitchen.Extras.Approve</c>;
/// <see cref="NeedsAction"/> counts the approved extras with a cancelled purchase in the caller's kitchens.</summary>
public sealed record ExtrasBadge(int PendingApproval, int NeedsAction);

public sealed record GetExtrasBadgeQuery : IQuery<ExtrasBadge>;

/// <summary>KFIX-1/F9 - the review's own gap: the dashboard named a LOT count
/// (<see cref="KitchenDashboard.ExpiredRawMaterialLots"/>) where R7 asked for quantities per
/// product. Additive, appended last on <see cref="KitchenDashboard"/> - the lot count's own
/// meaning is unchanged.</summary>
public sealed record ExpiredMaterialQty(Guid ProductId, decimal Quantity);

public sealed record GetKitchenDashboardQuery(Guid? KitchenId) : IQuery<KitchenDashboard>;

/// <summary>KS-A2 (P3): one sponsor (or «بدون راعٍ» - <see cref="SponsorSupplierId"/> null) over the
/// produced orders in range: orders, servings produced, and the servings of those batches distributed
/// and wasted (any date - they are the fate of the servings produced in range).</summary>
public sealed record MealsBySponsorReportRow(
    Guid? SponsorSupplierId, string SponsorNameAr, int OrdersProduced, decimal ServingsProduced, decimal ServingsDistributed, decimal ServingsWasted);

public sealed record MealsBySponsorReportPage(IReadOnlyList<MealsBySponsorReportRow> Items, int TotalCount);

public sealed record GetMealsBySponsorReportQuery(
    Guid? KitchenId, DateOnly? FromDate, DateOnly? ToDate, int Page, int PageSize, bool Export) : IQuery<MealsBySponsorReportPage>;
