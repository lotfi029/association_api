using System.Security.Cryptography;
using System.Text;

namespace Kitchen.Infrastructure.Deletion;

/// <summary>One record that depends on the row being deleted (D11: it must be deleted first). <see cref="Order"/> is the delete
/// order - deeper first (distributions and waste, then material documents, then lines, then meals).</summary>
internal sealed record PlanBlocker(string Entity, Guid Id, string Label, int Order);

/// <summary>
/// KV2-K9 + D11 (production without kitchens): what one delete removes - the row and its OWN parts only, per table (leaves first at
/// execution), the V3 documents to cancel, the servings that go back to their batches and the lines to recalculate - and the records
/// that depend on it (<see cref="Blockers"/>; no cascade: the delete is refused while any exists). Built by
/// <see cref="KitchenDeletePlanner"/>; <see cref="Token"/> fingerprints it so an execute can detect that it changed since the preview.
/// </summary>
internal sealed class DeletePlan(string entity, Guid entityId)
{
    /// <summary>Execution order: leaves first (the kit FK graph).</summary>
    public static readonly string[] Order =
    [
        "MealDistributionAllocations", "MealDistributionLines", "MealTransactions", "MealWaste", "MealDistributions", "MealBatches",
        "ProductionRunLines", "ProductionRuns", "LineMaterialMovements", "LineSnapshots", "ProductionLineStatusHistory", "ProductionExtraStatusHistory",
        "ProductionExtras", "ProductionLineIngredients", "MaterialRequestLines", "MaterialRequests", "KitchenReturnLines", "KitchenReturns",
        "MaterialWriteOffLines", "MaterialWriteOffs", "LineOtherCosts", "ProductionLines",
        "RecipeVersionIngredients", "RecipeVersions", "Meals", "MealCategories", "DistributionDestinations",
    ];

    /// <summary>Insert-only tables: deleted only through <c>kit.purge_rows</c>.</summary>
    public static readonly HashSet<string> Purged =
        ["MealTransactions", "ProductionExtraStatusHistory", "ProductionLineStatusHistory"];

    public string Entity { get; } = entity;
    public Guid EntityId { get; } = entityId;
    public string? Number { get; set; }

    public Dictionary<string, HashSet<Guid>> Rows { get; } = [];
    public HashSet<Guid> InvDocs { get; } = [];
    public Dictionary<Guid, int> BatchRestores { get; } = [];
    public HashSet<Guid> RecalcLines { get; } = [];
    public List<string> Notes { get; } = [];
    public List<PlanBlocker> Blockers { get; } = [];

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

    public void Block(string entity, Guid id, string label, int order)
    {
        if (!Blockers.Any(b => b.Entity == entity && b.Id == id))
        {
            Blockers.Add(new PlanBlocker(entity, id, label, order));
        }
    }

    public int RowCount => Rows.Values.Sum(r => r.Count);

    public string Token
    {
        get
        {
            StringBuilder sb = new();
            foreach ((string table, HashSet<Guid> ids) in Rows.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                sb.Append(table).Append(':').AppendJoin(',', ids.Order()).Append(';');
            }

            sb.Append("docs:").AppendJoin(',', InvDocs.Order()).Append(";restore:").AppendJoin(',', BatchRestores.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value}"))
                .Append(";blockers:").AppendJoin(',', Blockers.Select(b => b.Id).Order());
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16];
        }
    }
}
