using Kitchen.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Deletion;

/// <summary>
/// KV2-K9 (BRD §19.2): one planner per deletable entity; planners compose (a line asks its runs, a run its batch, a batch its
/// distributions). Reads ids only (no tracking). <b>AMS0002 (Kitchen non-handler list):</b> the engine's caller loaded the root
/// through its kitchen gate; every row added here belongs to that root's kitchen.
/// </summary>
#pragma warning disable AMS0002 // see the class doc: the root was scope-checked by the caller; children follow it
internal static class KitchenDeletePlanner
{
    public const string Run = "ProductionRun";
    public const string Line = "ProductionLine";
    public const string Request = "ProductionRequest";
    public const string MaterialRequest = "MaterialRequest";
    public const string Return = "KitchenReturn";
    public const string WriteOff = "MaterialWriteOff";
    public const string Extra = "ProductionExtra";
    private const string DistributionSource = nameof(Domain.Distributions.MealDistribution);
    private const string WasteSource = nameof(Domain.Meals.MealWaste);
    public const string Batch = "MealBatch";
    public const string Distribution = "MealDistribution";
    public const string Waste = "MealWaste";
    public const string OperationalPlan = "OperationalPlan";
    public const string MealPlan = "SeasonMealPlan";
    public const string Destination = "DistributionDestination";
    public const string Category = "MealCategory";
    public const string RecipeVersion = "RecipeVersion";
    public const string Meal = "Meal";
    public const string Sponsor = "SeasonSponsor";
    public const string Season = "Season";
    public const string Kitchen = "Kitchen";

    /// <summary>Builds the plan of <paramref name="entity"/>; null when the root does not exist.</summary>
    public static async Task<DeletePlan?> PlanAsync(KitchenDbContext db, string entity, Guid id, CancellationToken ct)
    {
        DeletePlan plan = new(entity, id);
        bool found = entity switch
        {
            Run => await RootAsync(plan, db.ProductionRuns.Where(x => x.Id == id).Select(x => new Root(x.KitchenId, x.SeasonId, x.Number)), ct) && await RunAsync(db, plan, id, ct),
            Line => await RootAsync(plan, db.ProductionLines.Where(x => x.Id == id).Select(x => new Root(x.KitchenId, x.SeasonId, x.Number)), ct) && await LineAsync(db, plan, id, ct),
            Request => await RootAsync(plan, db.ProductionRequests.Where(x => x.Id == id).Select(x => new Root(x.KitchenId, x.SeasonId, x.Number)), ct) && await RequestAsync(db, plan, id, ct),
            MaterialRequest => await RootAsync(plan, db.MaterialRequests.Where(x => x.Id == id).Select(x => new Root(x.KitchenId, x.SeasonId, x.Number)), ct) && await MaterialRequestAsync(db, plan, id, ct),
            Return => await RootAsync(plan, db.KitchenReturns.Where(x => x.Id == id).Select(x => new Root(x.KitchenId, x.SeasonId, x.Number)), ct) && await ReturnAsync(db, plan, id, ct),
            WriteOff => await RootAsync(plan, db.MaterialWriteOffs.Where(x => x.Id == id).Select(x => new Root(x.KitchenId, x.SeasonId, x.Number)), ct) && await WriteOffAsync(db, plan, id, ct),
            Extra => await RootAsync(plan, db.ProductionExtras.Where(x => x.Id == id).Select(x => new Root(x.KitchenId, x.SeasonId, x.Number)), ct) && await ExtraAsync(db, plan, id, ct),
            Batch => await RootAsync(plan, db.MealBatches.Where(x => x.Id == id).Select(x => new Root(x.KitchenId, x.SeasonId, x.Number)), ct) && await BatchAsync(db, plan, id, ct),
            Distribution => await RootAsync(plan, db.MealDistributions.Where(x => x.Id == id).Select(x => new Root(x.KitchenId, x.SeasonId, x.Number)), ct) && await DistributionAsync(db, plan, id, ct),
            Waste => await RootAsync(plan, db.MealWaste.Where(x => x.Id == id).Select(x => new Root(x.KitchenId, x.SeasonId, x.Number)), ct) && await WasteAsync(db, plan, id, ct),
            OperationalPlan => await RootAsync(plan, db.OperationalPlans.Where(x => x.Id == id).Select(x => new Root(x.KitchenId, x.SeasonId, x.Number)), ct) && await OperationalPlanAsync(db, plan, id, ct),
            MealPlan => await RootAsync(plan, db.SeasonMealPlans.Where(x => x.Id == id).Select(x => new Root(x.KitchenId, x.SeasonId, null)), ct) && await MealPlanAsync(db, plan, id, ct),
            Sponsor => await RootAsync(plan, db.SeasonSponsors.Where(x => x.Id == id).Join(db.Seasons, s => s.SeasonId, x => x.Id, (s, x) => new Root(x.KitchenId, x.Id, null)), ct) && plan.Add("SeasonSponsors", id),
            Season => await RootAsync(plan, db.Seasons.Where(x => x.Id == id).Select(x => new Root(x.KitchenId, x.Id, x.Code)), ct) && await SeasonAsync(db, plan, id, ct),
            Kitchen => await RootAsync(plan, db.Kitchens.Where(x => x.Id == id).Select(x => new Root(x.Id, null, null)), ct) && await KitchenAsync(db, plan, id, ct),
            Destination => await GlobalAsync(plan, db.DistributionDestinations.AnyAsync(x => x.Id == id, ct)) && Add(plan, "DistributionDestinations", id, () => plan.ClearDestinations.Add(id)),
            Category => await GlobalAsync(plan, db.MealCategories.AnyAsync(x => x.Id == id, ct)) && Add(plan, "MealCategories", id, () => plan.ClearCategories.Add(id)),
            RecipeVersion => await GlobalAsync(plan, db.RecipeVersions.AnyAsync(x => x.Id == id, ct)) && await RecipeVersionAsync(db, plan, id, ct),
            Meal => await GlobalAsync(plan, db.Meals.AnyAsync(x => x.Id == id, ct)) && await MealAsync(db, plan, id, ct),
            _ => false,
        };
        return found ? plan : null;
    }

    private sealed record Root(Guid KitchenId, Guid? SeasonId, string? Number);

    private static async Task<bool> RootAsync(DeletePlan plan, IQueryable<Root> query, CancellationToken ct)
    {
        Root? root = await query.AsNoTracking().FirstOrDefaultAsync(ct);
        if (root is null)
        {
            return false;
        }

        plan.KitchenId = root.KitchenId;
        plan.SeasonId = root.SeasonId;
        plan.Number = root.Number;
        plan.Kitchens.Add(root.KitchenId);
        if (root.SeasonId is { } s)
        {
            plan.Seasons.Add(s);
        }

        return true;
    }

    private static async Task<bool> GlobalAsync(DeletePlan plan, Task<bool> exists)
    {
        plan.KitchenId = Guid.Empty;
        return await exists;
    }

    private static bool Add(DeletePlan plan, string table, Guid id, Action then)
    {
        plan.Add(table, id);
        then();
        return true;
    }

    private static async Task<bool> RunAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        if (!plan.Add("ProductionRuns", id))
        {
            return true;
        }

        var run = await db.ProductionRuns.AsNoTracking().Where(r => r.Id == id).Select(r => new { r.LineId, r.KitchenId, r.SeasonId, r.SiDocumentId, r.SaDocumentId, r.BatchId })
            .FirstAsync(ct);
        plan.AddRange("ProductionRunLines", await db.ProductionRunLines.Where(l => l.RunId == id).Select(l => l.Id).ToListAsync(ct));
        plan.AddRange("LineMaterialMovements", await db.LineMaterialMovements.Where(m => m.SourceType == "ProductionRun" && m.SourceId == id).Select(m => m.Id).ToListAsync(ct));
        AddDocs(plan, run.SiDocumentId, run.SaDocumentId);
        if (run.BatchId is { } b)
        {
            await BatchAsync(db, plan, b, ct);
        }

        if (!plan.Has("ProductionLines", run.LineId))
        {
            plan.RecalcLines.Add(run.LineId);
            plan.AddRange("LineSnapshots", await db.LineSnapshots.Where(s => s.LineId == run.LineId).Select(s => s.Id).ToListAsync(ct));
            if (await db.ProductionLines.Where(l => l.Id == run.LineId).Select(l => l.OperationalPlanId).FirstOrDefaultAsync(ct) is { } p)
            {
                plan.RecalcPlans.Add(p);
            }
        }

        plan.Kitchens.Add(run.KitchenId);
        plan.Seasons.Add(run.SeasonId);
        return true;
    }

    private static async Task<bool> BatchAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        if (!plan.Add("MealBatches", id))
        {
            return true;
        }

        plan.BatchRestores.Remove(id);
        plan.AddRange("MealTransactions", await db.MealTransactions.Where(t => t.MealBatchId == id).Select(t => t.Id).ToListAsync(ct));
        plan.AddRange("MealWaste", await db.MealWaste.Where(w => w.MealBatchId == id).Select(w => w.Id).ToListAsync(ct));
        foreach (Guid d in await db.MealDistributionAllocations.Where(a => a.MealBatchId == id).Select(a => a.DistributionId).Distinct().ToListAsync(ct))
        {
            await DistributionAsync(db, plan, d, ct);
        }

        return true;
    }

    private static async Task<bool> DistributionAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        if (!plan.Add("MealDistributions", id))
        {
            return true;
        }

        MealDistributionStatus status = await db.MealDistributions.Where(d => d.Id == id).Select(d => d.Status).FirstAsync(ct);
        plan.AddRange("MealDistributionLines", await db.MealDistributionLines.Where(l => l.DistributionId == id).Select(l => l.Id).ToListAsync(ct));
        var allocations = await db.MealDistributionAllocations.Where(a => a.DistributionId == id).Select(a => new { a.Id, a.MealBatchId, a.Qty }).ToListAsync(ct);
        plan.AddRange("MealDistributionAllocations", allocations.Select(a => a.Id));
        // KZ review: the ledger index is (SourceDocumentType, SourceDocumentId) - name the type so it serves the read.
        plan.AddRange("MealTransactions", await db.MealTransactions
            .Where(t => t.SourceDocumentType == DistributionSource && t.SourceDocumentId == id).Select(t => t.Id).ToListAsync(ct));
        var waste = await db.MealWaste.Where(w => w.SourceDistributionId == id).Select(w => new { w.Id, w.MealBatchId, w.Quantity }).ToListAsync(ct);
        plan.AddRange("MealWaste", waste.Select(w => w.Id));
        List<Guid> wasteIds = [.. waste.Select(w => w.Id)];
        if (wasteIds.Count > 0)
        {
            plan.AddRange("MealTransactions", await db.MealTransactions
                .Where(t => t.SourceDocumentType == WasteSource && wasteIds.Contains(t.SourceDocumentId)).Select(t => t.Id).ToListAsync(ct));
        }

        // MD-10: the servings still out (a dispatched or delivered distribution's allocations; a cancelled one's expired part that
        // became waste) go back to their batches - unless the batch is deleted too.
        IEnumerable<(Guid Batch, int Qty)> back = status is MealDistributionStatus.Dispatched or MealDistributionStatus.Delivered
            ? allocations.Select(a => (a.MealBatchId, a.Qty))
            : status == MealDistributionStatus.Cancelled ? waste.Select(w => (w.MealBatchId, w.Quantity)) : [];
        foreach ((Guid batch, int qty) in back)
        {
            if (!plan.Has("MealBatches", batch))
            {
                plan.BatchRestores[batch] = plan.BatchRestores.GetValueOrDefault(batch) + qty;
            }
        }

        // A delivery shortfall's waste did not take from the batch but the allocation did: restoring the allocation brings those back.

        return true;
    }

    private static async Task<bool> WasteAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        var w = await db.MealWaste.Where(x => x.Id == id).Select(x => new { x.MealBatchId, x.Quantity, x.SourceDistributionId }).FirstAsync(ct);
        plan.Add("MealWaste", id);
        plan.AddRange("MealTransactions", await db.MealTransactions
            .Where(t => t.SourceDocumentType == WasteSource && t.SourceDocumentId == id).Select(t => t.Id).ToListAsync(ct));
        if (w.SourceDistributionId is null && !plan.Has("MealBatches", w.MealBatchId))
        {
            plan.BatchRestores[w.MealBatchId] = plan.BatchRestores.GetValueOrDefault(w.MealBatchId) + w.Quantity;
        }

        return true;
    }

    private static async Task<bool> LineAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        if (!plan.Add("ProductionLines", id))
        {
            return true;
        }

        plan.RecalcLines.Remove(id);
        plan.AddRange("ProductionRequestOtherCosts", await db.ProductionRequestOtherCosts.Where(o => o.LineId == id).Select(o => o.Id).ToListAsync(ct));
        var line = await db.ProductionLines.AsNoTracking().Where(l => l.Id == id).Select(l => new { l.KitchenId, l.SeasonId, l.OperationalPlanId }).FirstAsync(ct);
        foreach (Guid run in await db.ProductionRuns.Where(r => r.LineId == id).Select(r => r.Id).ToListAsync(ct))
        {
            await RunAsync(db, plan, run, ct);
        }

        foreach (Guid batch in await db.MealBatches.Where(b => b.ProductionLineId == id).Select(b => b.Id).ToListAsync(ct))
        {
            await BatchAsync(db, plan, batch, ct);
        }

        foreach (Guid mr in await db.MaterialRequests.Where(r => r.LineId == id).Select(r => r.Id).ToListAsync(ct))
        {
            await MaterialRequestAsync(db, plan, mr, ct);
        }

        foreach (Guid ret in await db.KitchenReturns.Where(r => r.LineId == id).Select(r => r.Id).ToListAsync(ct))
        {
            await ReturnAsync(db, plan, ret, ct);
        }

        foreach (Guid wo in await db.MaterialWriteOffs.Where(w => w.LineId == id).Select(w => w.Id).ToListAsync(ct))
        {
            await WriteOffAsync(db, plan, wo, ct);
        }

        foreach (Guid extra in await db.ProductionExtras.Where(x => x.ProductionLineId == id).Select(x => x.Id).ToListAsync(ct))
        {
            await ExtraAsync(db, plan, extra, ct);
        }

        plan.AddRange("ProductionLineIngredients", await db.ProductionLineIngredients.Where(i => i.LineId == id).Select(i => i.Id).ToListAsync(ct));
        plan.AddRange("ProductionLineStatusHistory", await db.ProductionLineStatusHistory.Where(h => h.LineId == id).Select(h => h.Id).ToListAsync(ct));
        plan.AddRange("LineMaterialMovements", await db.LineMaterialMovements.Where(m => m.LineId == id).Select(m => m.Id).ToListAsync(ct));
        plan.AddRange("LineSnapshots", await db.LineSnapshots.Where(s => s.LineId == id).Select(s => s.Id).ToListAsync(ct));
        if (line.OperationalPlanId is { } p)
        {
            plan.RecalcPlans.Add(p);
        }

        plan.Kitchens.Add(line.KitchenId);
        plan.Seasons.Add(line.SeasonId);
        if (await db.LineMaterialMovements.AnyAsync(m => m.LineId == id && m.InvDocumentId != null && m.SourceType == "PurchaseOrder", ct))
        {
            plan.Notes.Add("PurchaseReceiptKept");
        }

        return true;
    }

    private static async Task<bool> RequestAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        if (!plan.Add("ProductionRequests", id))
        {
            return true;
        }

        plan.AddRange("ProductionRequestOtherCosts", await db.ProductionRequestOtherCosts.Where(o => o.RequestId == id).Select(o => o.Id).ToListAsync(ct));
        plan.AddRange("ProductionRequestPriceOverrides", await db.ProductionRequestPriceOverrides.Where(o => o.RequestId == id).Select(o => o.Id).ToListAsync(ct));
        plan.AddRange("ProductionRequestCostSheets", await db.ProductionRequestCostSheets.Where(o => o.RequestId == id).Select(o => o.Id).ToListAsync(ct));

        foreach (Guid line in await db.ProductionLines.Where(l => l.RequestId == id).Select(l => l.Id).ToListAsync(ct))
        {
            await LineAsync(db, plan, line, ct);
        }

        return true;
    }

    private static async Task<bool> MaterialRequestAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        if (!plan.Add("MaterialRequests", id))
        {
            return true;
        }

        var mr = await db.MaterialRequests.AsNoTracking().Where(r => r.Id == id).Select(r => new { r.LineId, r.TransferDocumentId }).FirstAsync(ct);
        plan.AddRange("MaterialRequestLines", await db.MaterialRequestLines.Where(l => l.RequestId == id).Select(l => l.Id).ToListAsync(ct));
        plan.AddRange("LineMaterialMovements", await db.LineMaterialMovements.Where(m => m.SourceType == "MaterialRequest" && m.SourceId == id).Select(m => m.Id).ToListAsync(ct));
        AddDocs(plan, mr.TransferDocumentId);
        if (mr.LineId is { } line && !plan.Has("ProductionLines", line))
        {
            plan.RecalcLines.Add(line);
        }

        // KD-2: one transfer per warehouse is shared by the requests of one production request -
        // cancelling it removes every sibling's supply, so the siblings join the plan.
        if (mr.TransferDocumentId is { } doc)
        {
            foreach (Guid sibling in await db.MaterialRequests.AsNoTracking()
                .Where(r => r.TransferDocumentId == doc && r.Id != id).Select(r => r.Id).ToListAsync(ct))
            {
                await MaterialRequestAsync(db, plan, sibling, ct);
            }
        }

        return true;
    }

    private static async Task<bool> ReturnAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        if (!plan.Add("KitchenReturns", id))
        {
            return true;
        }

        var ret = await db.KitchenReturns.AsNoTracking().Where(r => r.Id == id).Select(r => new { r.LineId, r.TransferDocumentId }).FirstAsync(ct);
        plan.AddRange("KitchenReturnLines", await db.KitchenReturnLines.Where(l => l.ReturnId == id).Select(l => l.Id).ToListAsync(ct));
        plan.AddRange("LineMaterialMovements", await db.LineMaterialMovements.Where(m => m.SourceType == "KitchenReturn" && m.SourceId == id).Select(m => m.Id).ToListAsync(ct));
        AddDocs(plan, ret.TransferDocumentId);
        if (ret.LineId is { } line && !plan.Has("ProductionLines", line))
        {
            plan.RecalcLines.Add(line);
        }

        return true;
    }

    private static async Task<bool> WriteOffAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        if (!plan.Add("MaterialWriteOffs", id))
        {
            return true;
        }

        var wo = await db.MaterialWriteOffs.AsNoTracking().Where(r => r.Id == id).Select(r => new { r.LineId, r.SaDocumentId }).FirstAsync(ct);
        plan.AddRange("MaterialWriteOffLines", await db.MaterialWriteOffLines.Where(l => l.WriteOffId == id).Select(l => l.Id).ToListAsync(ct));
        plan.AddRange("LineMaterialMovements", await db.LineMaterialMovements.Where(m => m.SourceType == "MaterialWriteOff" && m.SourceId == id).Select(m => m.Id).ToListAsync(ct));
        AddDocs(plan, wo.SaDocumentId);
        if (wo.LineId is { } line && !plan.Has("ProductionLines", line))
        {
            plan.RecalcLines.Add(line);
        }

        return true;
    }

    private static async Task<bool> ExtraAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        if (!plan.Add("ProductionExtras", id))
        {
            return true;
        }

        plan.AddRange("ProductionExtraStatusHistory", await db.ProductionExtraStatusHistory.Where(h => h.ExtraId == id).Select(h => h.Id).ToListAsync(ct));
        plan.AddRange("ProductionLineIngredients", await db.ProductionLineIngredients.Where(i => i.ExtraId == id).Select(i => i.Id).ToListAsync(ct));
        return true;
    }

    private static async Task<bool> OperationalPlanAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        if (!plan.Add("OperationalPlans", id))
        {
            return true;
        }

        plan.AddRange("OperationalPlanHistory", await db.OperationalPlanHistory.Where(h => h.PlanId == id).Select(h => h.Id).ToListAsync(ct));
        foreach (Guid line in await db.ProductionLines.Where(l => l.OperationalPlanId == id).Select(l => l.Id).ToListAsync(ct))
        {
            if (!plan.Has("ProductionLines", line))
            {
                plan.UnplanLines.Add(line);
            }
        }

        plan.RecalcPlans.Remove(id);
        return true;
    }

    /// <summary>MP-5 + D-17: the meal plan's operational plans go; when lines still use the meal plan (they must keep one, MP-2) the
    /// row stays as an auto meal plan with no target instead of being deleted.</summary>
    private static async Task<bool> MealPlanAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        foreach (Guid op in await db.OperationalPlans.Where(p => p.MealPlanId == id).Select(p => p.Id).ToListAsync(ct))
        {
            await OperationalPlanAsync(db, plan, op, ct);
        }

        // KZ fix: plan.Has can't translate to SQL - read the meal plan's line ids, then test them in memory.
        List<Guid> mealPlanLines = await db.ProductionLines.Where(l => l.MealPlanId == id).Select(l => l.Id).ToListAsync(ct);
        if (mealPlanLines.Any(l => !plan.Has("ProductionLines", l)))
        {
            plan.ResetMealPlans.Add(id);
            return true;
        }

        plan.Add("SeasonMealPlans", id);
        plan.AddRange("SeasonMealPlanHistory", await db.SeasonMealPlanHistory.Where(h => h.MealPlanId == id).Select(h => h.Id).ToListAsync(ct));
        return true;
    }

    private static async Task<bool> RecipeVersionAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        foreach (var line in await db.ProductionLines.Where(l => l.RecipeVersionId == id).Select(l => new { l.Id, l.KitchenId }).ToListAsync(ct))
        {
            await LineAsync(db, plan, line.Id, ct);
        }

        plan.Add("RecipeVersions", id);
        plan.AddRange("RecipeVersionIngredients", await db.RecipeVersionIngredients.Where(i => i.VersionId == id).Select(i => i.Id).ToListAsync(ct));
        return true;
    }

    private static async Task<bool> MealAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        foreach (Guid d in await db.MealDistributionLines.Where(l => l.MealId == id).Select(l => l.DistributionId).Distinct().ToListAsync(ct))
        {
            await DistributionAsync(db, plan, d, ct);
        }

        foreach (Guid line in await db.ProductionLines.Where(l => l.MealId == id).Select(l => l.Id).ToListAsync(ct))
        {
            await LineAsync(db, plan, line, ct);
        }

        foreach (Guid extra in await db.ProductionExtras.Where(x => x.MealId == id).Select(x => x.Id).ToListAsync(ct))
        {
            await ExtraAsync(db, plan, extra, ct);
        }

        foreach (Guid mp in await db.SeasonMealPlans.Where(m => m.MealId == id).Select(m => m.Id).ToListAsync(ct))
        {
            await MealPlanAsync(db, plan, mp, ct);
        }

        foreach (Guid v in await db.RecipeVersions.Where(v => v.MealId == id).Select(v => v.Id).ToListAsync(ct))
        {
            await RecipeVersionAsync(db, plan, v, ct);
        }

        plan.Add("Meals", id);
        return true;
    }

    private static async Task<bool> SeasonAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        foreach (Guid d in await db.MealDistributions.Where(d => d.SeasonId == id).Select(d => d.Id).ToListAsync(ct))
        {
            await DistributionAsync(db, plan, d, ct);
        }

        foreach (Guid r in await db.ProductionRequests.Where(r => r.SeasonId == id).Select(r => r.Id).ToListAsync(ct))
        {
            await RequestAsync(db, plan, r, ct);
        }

        foreach (Guid w in await db.MealWaste.Where(w => w.SeasonId == id).Select(w => w.Id).ToListAsync(ct))
        {
            await WasteAsync(db, plan, w, ct);
        }

        foreach (Guid mr in await db.MaterialRequests.Where(r => r.SeasonId == id).Select(r => r.Id).ToListAsync(ct))
        {
            await MaterialRequestAsync(db, plan, mr, ct);
        }

        foreach (Guid ret in await db.KitchenReturns.Where(r => r.SeasonId == id).Select(r => r.Id).ToListAsync(ct))
        {
            await ReturnAsync(db, plan, ret, ct);
        }

        foreach (Guid wo in await db.MaterialWriteOffs.Where(w => w.SeasonId == id).Select(w => w.Id).ToListAsync(ct))
        {
            await WriteOffAsync(db, plan, wo, ct);
        }

        foreach (Guid mp in await db.SeasonMealPlans.Where(m => m.SeasonId == id).Select(m => m.Id).ToListAsync(ct))
        {
            foreach (Guid op in await db.OperationalPlans.Where(p => p.MealPlanId == mp).Select(p => p.Id).ToListAsync(ct))
            {
                await OperationalPlanAsync(db, plan, op, ct);
            }

            plan.Add("SeasonMealPlans", mp);
            plan.AddRange("SeasonMealPlanHistory", await db.SeasonMealPlanHistory.Where(h => h.MealPlanId == mp).Select(h => h.Id).ToListAsync(ct));
        }

        plan.AddRange("SeasonSponsors", await db.SeasonSponsors.Where(s => s.SeasonId == id).Select(s => s.Id).ToListAsync(ct));
        plan.AddRange("SeasonReportSnapshots", await db.SeasonReportSnapshots.Where(s => s.SeasonId == id).Select(s => s.Id).ToListAsync(ct));
        plan.UnplanLines.Clear();
        plan.Add("Seasons", id);
        return true;
    }

    private static async Task<bool> KitchenAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        foreach (Guid season in await db.Seasons.Where(s => s.KitchenId == id).OrderBy(s => s.Id).Select(s => s.Id).ToListAsync(ct))
        {
            plan.Seasons.Add(season);
            await SeasonAsync(db, plan, season, ct);
        }

        plan.StaffOfKitchens.Add(id);
        plan.Add("Kitchens", id);
        return true;
    }

    private static void AddDocs(DeletePlan plan, params Guid?[] docs)
    {
        foreach (Guid? d in docs)
        {
            if (d is { } id)
            {
                plan.InvDocs.Add(id);
            }
        }
    }
}
#pragma warning restore AMS0002
