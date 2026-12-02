using Kitchen.Domain.Enums;

namespace Kitchen.Domain.Lines;

/// <summary>
/// KPW (2026-12-02): a line shows five statuses plus «ملغى». Older stored values are never rewritten (BR-007) - they are
/// mapped here on read: AwaitingPurchase and MaterialsRejected → AwaitingMaterials, PartiallyProduced and ToClose →
/// InProduction, ClosedShort → Produced (with <see cref="IsShort"/>).
/// </summary>
internal static class LineStatusView
{
    public static ProductionLineStatus Display(ProductionLineStatus stored) => stored switch
    {
        ProductionLineStatus.AwaitingPurchase or ProductionLineStatus.MaterialsRejected => ProductionLineStatus.AwaitingMaterials,
        ProductionLineStatus.PartiallyProduced or ProductionLineStatus.ToClose => ProductionLineStatus.InProduction,
        ProductionLineStatus.ClosedShort => ProductionLineStatus.Produced,
        _ => stored,
    };

    /// <summary>Every stored value a display status stands for (the list filter and the facets).</summary>
    public static ProductionLineStatus[] StoredFor(ProductionLineStatus display) => display switch
    {
        ProductionLineStatus.AwaitingMaterials =>
            [ProductionLineStatus.AwaitingMaterials, ProductionLineStatus.AwaitingPurchase, ProductionLineStatus.MaterialsRejected],
        ProductionLineStatus.InProduction =>
            [ProductionLineStatus.InProduction, ProductionLineStatus.PartiallyProduced, ProductionLineStatus.ToClose],
        ProductionLineStatus.Produced => [ProductionLineStatus.Produced, ProductionLineStatus.ClosedShort],
        _ => [display],
    };

    /// <summary>Finished with fewer servings than planned («أقل من المطلوب»).</summary>
    public static bool IsShort(ProductionLineStatus stored, int produced, int planned) =>
        stored == ProductionLineStatus.ClosedShort || stored == ProductionLineStatus.Produced && produced < planned;

    /// <summary>The five shown statuses plus «ملغى», in screen order.</summary>
    public static readonly ProductionLineStatus[] Shown =
    [
        ProductionLineStatus.Draft, ProductionLineStatus.AwaitingMaterials, ProductionLineStatus.Ready,
        ProductionLineStatus.InProduction, ProductionLineStatus.Produced, ProductionLineStatus.Cancelled,
    ];
}
