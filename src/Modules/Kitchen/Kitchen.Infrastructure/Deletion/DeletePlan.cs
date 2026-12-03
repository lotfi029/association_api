using System.Security.Cryptography;
using System.Text;

namespace Kitchen.Infrastructure.Deletion;

/// <summary>
/// KV2-K9 (ADR-KV2-2, BRD §19): what one delete takes with it - kitchen rows per table (leaves first at execution), the V3
/// documents to cancel, the batches whose servings come back, the lines to unplan and the figures to recalculate. Built by
/// <see cref="KitchenDeletePlanner"/>; <see cref="Token"/> fingerprints it so an execute can detect that it changed since the preview.
/// </summary>
internal sealed class DeletePlan(string entity, Guid entityId)
{
    /// <summary>Execution order: leaves first (the kit FK graph, checked against pg_constraint at K9).</summary>
    public static readonly string[] Order =
    [
        "MealDistributionAllocations", "MealDistributionLines", "MealTransactions", "MealWaste", "MealDistributions", "MealBatches",
        "ProductionRunLines", "ProductionRuns", "LineMaterialMovements", "LineSnapshots", "ProductionLineStatusHistory", "ProductionExtraStatusHistory",
        "ProductionExtras", "ProductionLineIngredients", "MaterialRequestLines", "MaterialRequests", "KitchenReturnLines", "KitchenReturns",
        "MaterialWriteOffLines", "MaterialWriteOffs", "ProductionRequestOtherCosts", "ProductionLines", "ProductionRequestPriceOverrides", "ProductionRequestCostSheets", "ProductionRequests", "OperationalPlanHistory", "OperationalPlans",
        "SeasonMealPlanHistory", "SeasonMealPlans", "RecipeVersionIngredients", "RecipeVersions", "Meals", "MealCategories", "DistributionDestinations",
        "SeasonSponsors", "SeasonReportSnapshots", "Seasons", "KitchenStaff", "Kitchens",
    ];

    /// <summary>Insert-only tables: deleted only through <c>kit.purge_rows</c>.</summary>
    public static readonly HashSet<string> Purged =
        ["MealTransactions", "ProductionExtraStatusHistory", "ProductionLineStatusHistory", "OperationalPlanHistory", "SeasonMealPlanHistory"];

    /// <summary>Rows that make a delete "with effects" (posted facts) besides the cancelled V3 documents.</summary>
    public static readonly HashSet<string> Posted = ["ProductionRuns", "MealBatches", "MealWaste", "MealDistributionAllocations", "LineMaterialMovements"];

    public string Entity { get; } = entity;
    public Guid EntityId { get; } = entityId;
    public string? Number { get; set; }
    public Guid KitchenId { get; set; }
    public Guid? SeasonId { get; set; }

    public Dictionary<string, HashSet<Guid>> Rows { get; } = [];

    /// <summary>KitchenStaff has a composite key: its rows are deleted by kitchen id. KST: the table is unmapped but kept
    /// (BR-007), so a kitchen delete still removes its old staff rows through raw SQL.</summary>
    public HashSet<Guid> StaffOfKitchens { get; } = [];

    public HashSet<Guid> InvDocs { get; } = [];
    public Dictionary<Guid, int> BatchRestores { get; } = [];
    public HashSet<Guid> UnplanLines { get; } = [];
    public HashSet<Guid> ClearDestinations { get; } = [];
    public HashSet<Guid> ClearCategories { get; } = [];
    public HashSet<Guid> ResetMealPlans { get; } = [];
    public HashSet<Guid> RecalcLines { get; } = [];
    public HashSet<Guid> RecalcPlans { get; } = [];
    public HashSet<Guid> Kitchens { get; } = [];
    public HashSet<Guid> Seasons { get; } = [];
    public List<string> Notes { get; } = [];

    public bool Has(string table, Guid id) => Rows.TryGetValue(table, out HashSet<Guid>? ids) && ids.Contains(id);

    /// <summary>Adds a row; false when it was already in the plan (planners stop recursing there).</summary>
    public bool Add(string table, Guid id)
    {
        if (!Rows.TryGetValue(table, out HashSet<Guid>? ids))
        {
            Rows[table] = ids = [];
        }

        return ids.Add(id);
    }

    public void AddRange(string table, IEnumerable<Guid> ids)
    {
        foreach (Guid id in ids)
        {
            Add(table, id);
        }
    }

    public int RowCount => Rows.Values.Sum(r => r.Count) + StaffOfKitchens.Count;

    /// <summary>More than the record itself (D8: the user must confirm «حذف المرتبطات أيضًا»).</summary>
    public bool Cascades =>
        Rows.Where(kv => !Purged.Contains(kv.Key)).Sum(kv => kv.Value.Count) > 1 || InvDocs.Count > 0 || BatchRestores.Count > 0 || StaffOfKitchens.Count > 0;

    public bool WithEffects => InvDocs.Count > 0 || BatchRestores.Count > 0 || Rows.Keys.Any(Posted.Contains);

    public string Token
    {
        get
        {
            StringBuilder sb = new();
            foreach ((string table, HashSet<Guid> ids) in Rows.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                sb.Append(table).Append(':').AppendJoin(',', ids.Order()).Append(';');
            }

            sb.Append("docs:").AppendJoin(',', InvDocs.Order()).Append(";restore:").AppendJoin(',', BatchRestores.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value}"));
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16];
        }
    }
}
