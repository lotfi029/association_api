using BuildingBlocks;
using Kitchen.Contracts;
using Kitchen.Contracts.MealsOut;
using Kitchen.Contracts.Production;
using SharedKernel;

namespace Kitchen.Application.Features.Shared;

/// <summary>
/// KZ review (FIX-2 D2 carried into KV2): every kitchen read that returns money nulls it for a caller without
/// <c>Kitchen.Costing.View</c> - on read, never in a stored snapshot (the frozen line card keeps its figures). A new read with a money
/// field calls one of these.
/// </summary>
internal static class CostVisibility
{
    public static bool Visible(ICurrentUser user) => user.HasPermission(KitchenPermissions.Costing.View);

    public static ProductionLineSummary Redact(ProductionLineSummary l, bool visible) => visible ? l : l with { EstCost = null, EstPerServing = null };

    public static ProductionRunSummary Redact(ProductionRunSummary r, bool visible) => visible ? r : r with
    {
        Cost = null,
        CostPerServing = null,
        WasteCost = null,
        Lines = [.. r.Lines.Select(x => x with { Rate = null })],
    };

    public static MealBatchSummary Redact(MealBatchSummary b, bool visible) => visible ? b : b with { UnitCost = null, MaterialsUnitCost = null, OtherUnitCost = null };

    public static KitchenStoreItem Redact(KitchenStoreItem i, bool visible) => visible ? i : i with { Rate = null, Value = null };

    public static LineMovementItem Redact(LineMovementItem m, bool visible) => visible ? m : m with { Value = null };

    public static SupplyPlanItem Redact(SupplyPlanItem i, bool visible) => visible ? i : i with { Rate = null };

    /// <summary>PWK: a line's materials - the figures stay, the money goes.</summary>
    public static LineMaterialsView Redact(LineMaterialsView m, bool visible) => visible ? m : m with
    {
        TotalValue = null,
        Items = [.. m.Items.Select(i => i with { UnitPrice = null, Value = null })],
    };

    // KV2-RV (17): the remaining kitchen reads that carried money.
    public static KitchenReturnSummary Redact(KitchenReturnSummary r, bool visible) => visible ? r : r with { Lines = [.. r.Lines.Select(l => l with { Value = null })] };

    public static MaterialWriteOffSummary Redact(MaterialWriteOffSummary w, bool visible) => visible ? w : w with { Lines = [.. w.Lines.Select(l => l with { Value = null })] };

    public static ReceivedTransferItem Redact(ReceivedTransferItem i, bool visible) => visible ? i : i with { Rate = null, TransitLossValue = null };

    public static ReceiveTransferResult Redact(ReceiveTransferResult r, bool visible) => visible ? r : r with { Lines = [.. r.Lines.Select(l => Redact(l, false))] };

    public static MealStockMove Redact(MealStockMove m, bool visible) => visible ? m : m with { UnitCost = null };

    public static KitchenTransferItem Redact(KitchenTransferItem t, bool visible) => visible ? t : t with { Lines = [.. t.Lines.Select(l => Redact(l, false))] };

    public static ProductionExtraPreview Redact(ProductionExtraPreview p, bool visible) => visible ? p : p with
    {
        UnitValue = null,
        Value = null,
        EstCost = null,
        EstPerServing = null,
        NewPerServing = null,
    };

    /// <summary>Plan A1: extras have no approver any more - their value follows <c>Kitchen.Costing.View</c> like every other kitchen figure.</summary>
    public static bool ExtraMoneyVisible(ICurrentUser user) => Visible(user);

    public static ProductionLineCard Redact(ProductionLineCard c, bool visible) => visible ? c : c with
    {
        Line = Redact(c.Line, false),
        Materials = [.. c.Materials.Select(m => m with { ConsumedValue = null, WastedValue = null })],
        OneServing = [.. c.OneServing.Select(m => m with { ConsumedValue = null, WastedValue = null })],
        Cost = new LineCardCost(null, null, null, null, null, null, null, null, null),
        Supply = [.. c.Supply.Select(s => s with { TransitLossValue = null })],
        Runs = [.. c.Runs.Select(r => r with { Cost = null, WasteCost = null })],
    };
}
