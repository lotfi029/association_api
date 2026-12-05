using Kitchen.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Deletion;

/// <summary>
/// KV2-K9 + D11 (production without kitchens): one planner per deletable entity. A row takes its OWN parts with it (a run its run
/// lines, movements, documents and meal batch; a line its runs, batches, extras, other costs and history; a distribution its lines,
/// allocations, ledger rows and waste). Anything else that points at it is a <see cref="PlanBlocker"/>: no cascade - the delete is
/// refused until those records are deleted first, in the order the blockers give. Reads ids only (no tracking).
/// <b>AMS0002 (Kitchen non-handler list):</b> production has no kitchen scope any more (every holder of a kitchen permission sees
/// every row); the engine's caller checked the delete permission of the root.
/// </summary>
#pragma warning disable AMS0002 // see the class doc
internal static class KitchenDeletePlanner
{
    public const string Run = "ProductionRun";
    public const string Line = "ProductionLine";
    public const string MaterialRequest = "MaterialRequest";
    public const string Return = "KitchenReturn";
    public const string WriteOff = "MaterialWriteOff";
    public const string Extra = "ProductionExtra";
    private const string DistributionSource = nameof(Domain.Distributions.MealDistribution);
    private const string WasteSource = nameof(Domain.Meals.MealWaste);
    public const string Batch = "MealBatch";
    public const string Distribution = "MealDistribution";
    public const string Waste = "MealWaste";
    public const string Destination = "DistributionDestination";
    public const string Category = "MealCategory";
    public const string RecipeVersion = "RecipeVersion";
    public const string Meal = "Meal";

    /// <summary>Delete order of the blockers: the deepest dependents first.</summary>
    private const int OrderMealsOut = 1;
    private const int OrderMaterials = 2;
    private const int OrderLines = 3;
    private const int OrderMeals = 4;

    /// <summary>Builds the plan of <paramref name="entity"/>; null when the root does not exist.</summary>
    public static async Task<DeletePlan?> PlanAsync(KitchenDbContext db, string entity, Guid id, CancellationToken ct)
    {
        DeletePlan plan = new(entity, id);
        string? number = entity switch
        {
            Run => await db.ProductionRuns.Where(x => x.Id == id).Select(x => x.Number).FirstOrDefaultAsync(ct),
            Line => await db.ProductionLines.Where(x => x.Id == id).Select(x => x.Number).FirstOrDefaultAsync(ct),
            MaterialRequest => await db.MaterialRequests.Where(x => x.Id == id).Select(x => x.Number).FirstOrDefaultAsync(ct),
            Return => await db.KitchenReturns.Where(x => x.Id == id).Select(x => x.Number).FirstOrDefaultAsync(ct),
            WriteOff => await db.MaterialWriteOffs.Where(x => x.Id == id).Select(x => x.Number).FirstOrDefaultAsync(ct),
            Extra => await db.ProductionExtras.Where(x => x.Id == id).Select(x => x.Number).FirstOrDefaultAsync(ct),
            Batch => await db.MealBatches.Where(x => x.Id == id).Select(x => x.Number).FirstOrDefaultAsync(ct),
            Distribution => await db.MealDistributions.Where(x => x.Id == id).Select(x => x.Number).FirstOrDefaultAsync(ct),
            Waste => await db.MealWaste.Where(x => x.Id == id).Select(x => x.Number).FirstOrDefaultAsync(ct),
            Destination => await db.DistributionDestinations.Where(x => x.Id == id).Select(x => x.NameAr).FirstOrDefaultAsync(ct),
            Category => await db.MealCategories.Where(x => x.Id == id).Select(x => x.NameAr).FirstOrDefaultAsync(ct),
            RecipeVersion => await db.RecipeVersions.Where(x => x.Id == id).Select(x => x.Code).FirstOrDefaultAsync(ct),
            Meal => await db.Meals.Where(x => x.Id == id).Select(x => x.NameAr).FirstOrDefaultAsync(ct),
            _ => null,
        };
        if (number is null)
        {
            return null;
        }

        plan.Number = number;
        switch (entity)
        {
            case Run:
                await RunAsync(db, plan, id, ct);
                break;
            case Line:
                await LineAsync(db, plan, id, ct);
                break;
            case MaterialRequest:
                await MaterialRequestAsync(db, plan, id, ct);
                break;
            case Return:
                await ReturnAsync(db, plan, id, ct);
                break;
            case WriteOff:
                await WriteOffAsync(db, plan, id, ct);
                break;
            case Extra:
                await ExtraAsync(db, plan, id, ct);
                break;
            case Batch:
                await BatchAsync(db, plan, id, ct);
                break;
            case Distribution:
                await DistributionAsync(db, plan, id, ct);
                break;
            case Waste:
                await WasteAsync(db, plan, id, ct);
                break;
            case Destination:
                await DestinationAsync(db, plan, id, ct);
                break;
            case Category:
                await CategoryAsync(db, plan, id, ct);
                break;
            case RecipeVersion:
                await RecipeVersionAsync(db, plan, id, ct);
                break;
            case Meal:
                await MealAsync(db, plan, id, ct);
                break;
        }

        return plan;
    }

    /// <summary>The Arabic words the delete message uses for each entity (arg 0 of <c>Delete.HasDependents</c>).</summary>
    public static string What(string entity, string? number) => entity switch
    {
        Run => $"تشغيل الإنتاج {number}",
        Line => $"بند الإنتاج {number}",
        MaterialRequest => $"طلب المواد {number}",
        Return => $"المرتجع {number}",
        WriteOff => $"شطب المواد {number}",
        Extra => $"المادة الإضافية {number}",
        Batch => $"دفعة الوجبات {number}",
        Distribution => $"التوزيع {number}",
        Waste => $"هدر الوجبات {number}",
        Destination => $"جهة التوزيع «{number}»",
        Category => $"تصنيف الوجبات «{number}»",
        RecipeVersion => $"نسخة الوصفة {number}",
        Meal => $"الوجبة «{number}»",
        _ => number ?? entity,
    };

    private static async Task RunAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        if (!plan.Add("ProductionRuns", id))
        {
            return;
        }

        var run = await db.ProductionRuns.AsNoTracking().Where(r => r.Id == id).Select(r => new { r.LineId, r.SiDocumentId, r.SaDocumentId, r.BatchId })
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
        }
    }

    /// <summary>A batch takes its own ledger rows; the distributions that took from it and the waste recorded on it by hand (or by
    /// the expiry job) depend on it.</summary>
    private static async Task BatchAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        if (!plan.Add("MealBatches", id))
        {
            return;
        }

        plan.BatchRestores.Remove(id);
        plan.AddRange("MealTransactions", await db.MealTransactions.Where(t => t.MealBatchId == id).Select(t => t.Id).ToListAsync(ct));
        var distributions = await db.MealDistributionAllocations.Where(a => a.MealBatchId == id)
            .Join(db.MealDistributions, a => a.DistributionId, d => d.Id, (a, d) => new { d.Id, d.Number })
            .Distinct().ToListAsync(ct);
        foreach (var d in distributions)
        {
            plan.Block(Distribution, d.Id, What(Distribution, d.Number), OrderMealsOut);
        }

        foreach (var w in await db.MealWaste.Where(w => w.MealBatchId == id && w.SourceDistributionId == null).Select(w => new { w.Id, w.Number }).ToListAsync(ct))
        {
            plan.Block(Waste, w.Id, What(Waste, w.Number), OrderMealsOut);
        }

        // A distribution's own waste (a shortfall, an expired cancel) goes with that distribution; while it blocks, the batch stays.
    }

    private static async Task DistributionAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        if (!plan.Add("MealDistributions", id))
        {
            return;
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
        // became waste) go back to their batches.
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
    }

    private static async Task WasteAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        var w = await db.MealWaste.Where(x => x.Id == id).Select(x => new { x.MealBatchId, x.Quantity, x.SourceDistributionId }).FirstAsync(ct);
        if (w.SourceDistributionId is { } source)
        {
            // A distribution's own waste is part of that distribution: delete the distribution instead.
            string? number = await db.MealDistributions.Where(d => d.Id == source).Select(d => d.Number).FirstOrDefaultAsync(ct);
            plan.Block(Distribution, source, What(Distribution, number), OrderMealsOut);
            return;
        }

        plan.Add("MealWaste", id);
        plan.AddRange("MealTransactions", await db.MealTransactions
            .Where(t => t.SourceDocumentType == WasteSource && t.SourceDocumentId == id).Select(t => t.Id).ToListAsync(ct));
        if (!plan.Has("MealBatches", w.MealBatchId))
        {
            plan.BatchRestores[w.MealBatchId] = plan.BatchRestores.GetValueOrDefault(w.MealBatchId) + w.Quantity;
        }
    }

    /// <summary>A line takes its runs, batches, extras, other costs, ingredients, history and movements; its material requests,
    /// returns and write-offs (and whatever depends on its batches) must be deleted first.</summary>
    private static async Task LineAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        if (!plan.Add("ProductionLines", id))
        {
            return;
        }

        plan.RecalcLines.Remove(id);
        plan.AddRange("LineOtherCosts", await db.LineOtherCosts.Where(o => o.LineId == id).Select(o => o.Id).ToListAsync(ct));
        foreach (Guid run in await db.ProductionRuns.Where(r => r.LineId == id).Select(r => r.Id).ToListAsync(ct))
        {
            await RunAsync(db, plan, run, ct);
        }

        foreach (Guid batch in await db.MealBatches.Where(b => b.ProductionLineId == id).Select(b => b.Id).ToListAsync(ct))
        {
            await BatchAsync(db, plan, batch, ct);
        }

        foreach (var mr in await db.MaterialRequests.Where(r => r.LineId == id).Select(r => new { r.Id, r.Number }).ToListAsync(ct))
        {
            plan.Block(MaterialRequest, mr.Id, What(MaterialRequest, mr.Number), OrderMaterials);
        }

        foreach (var ret in await db.KitchenReturns.Where(r => r.LineId == id).Select(r => new { r.Id, r.Number }).ToListAsync(ct))
        {
            plan.Block(Return, ret.Id, What(Return, ret.Number), OrderMaterials);
        }

        foreach (var wo in await db.MaterialWriteOffs.Where(w => w.LineId == id).Select(w => new { w.Id, w.Number }).ToListAsync(ct))
        {
            plan.Block(WriteOff, wo.Id, What(WriteOff, wo.Number), OrderMaterials);
        }

        foreach (Guid extra in await db.ProductionExtras.Where(x => x.ProductionLineId == id).Select(x => x.Id).ToListAsync(ct))
        {
            await ExtraAsync(db, plan, extra, ct);
        }

        plan.AddRange("ProductionLineIngredients", await db.ProductionLineIngredients.Where(i => i.LineId == id).Select(i => i.Id).ToListAsync(ct));
        plan.AddRange("ProductionLineStatusHistory", await db.ProductionLineStatusHistory.Where(h => h.LineId == id).Select(h => h.Id).ToListAsync(ct));
        plan.AddRange("LineMaterialMovements", await db.LineMaterialMovements.Where(m => m.LineId == id).Select(m => m.Id).ToListAsync(ct));
        plan.AddRange("LineSnapshots", await db.LineSnapshots.Where(s => s.LineId == id).Select(s => s.Id).ToListAsync(ct));
        if (await db.LineMaterialMovements.AnyAsync(m => m.LineId == id && m.InvDocumentId != null && m.SourceType == "PurchaseOrder", ct))
        {
            plan.Notes.Add("PurchaseReceiptKept");
        }
    }

    /// <summary>A material request takes its lines, movements and transfer; a sibling sharing that transfer must go first.</summary>
    private static async Task MaterialRequestAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        if (!plan.Add("MaterialRequests", id))
        {
            return;
        }

        var mr = await db.MaterialRequests.AsNoTracking().Where(r => r.Id == id).Select(r => new { r.LineId, r.TransferDocumentId }).FirstAsync(ct);
        plan.AddRange("MaterialRequestLines", await db.MaterialRequestLines.Where(l => l.RequestId == id).Select(l => l.Id).ToListAsync(ct));
        plan.AddRange("LineMaterialMovements", await db.LineMaterialMovements.Where(m => m.SourceType == "MaterialRequest" && m.SourceId == id).Select(m => m.Id).ToListAsync(ct));
        AddDocs(plan, mr.TransferDocumentId);
        if (mr.LineId is { } line && !plan.Has("ProductionLines", line))
        {
            plan.RecalcLines.Add(line);
        }

        if (mr.TransferDocumentId is { } doc)
        {
            foreach (var sibling in await db.MaterialRequests.AsNoTracking()
                .Where(r => r.TransferDocumentId == doc && r.Id != id).Select(r => new { r.Id, r.Number }).ToListAsync(ct))
            {
                plan.Block(MaterialRequest, sibling.Id, What(MaterialRequest, sibling.Number), OrderMaterials);
            }
        }
    }

    private static async Task ReturnAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        if (!plan.Add("KitchenReturns", id))
        {
            return;
        }

        var ret = await db.KitchenReturns.AsNoTracking().Where(r => r.Id == id).Select(r => new { r.LineId, r.TransferDocumentId }).FirstAsync(ct);
        plan.AddRange("KitchenReturnLines", await db.KitchenReturnLines.Where(l => l.ReturnId == id).Select(l => l.Id).ToListAsync(ct));
        plan.AddRange("LineMaterialMovements", await db.LineMaterialMovements.Where(m => m.SourceType == "KitchenReturn" && m.SourceId == id).Select(m => m.Id).ToListAsync(ct));
        AddDocs(plan, ret.TransferDocumentId);
        if (ret.LineId is { } line && !plan.Has("ProductionLines", line))
        {
            plan.RecalcLines.Add(line);
        }
    }

    private static async Task WriteOffAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        if (!plan.Add("MaterialWriteOffs", id))
        {
            return;
        }

        var wo = await db.MaterialWriteOffs.AsNoTracking().Where(r => r.Id == id).Select(r => new { r.LineId, r.SaDocumentId }).FirstAsync(ct);
        plan.AddRange("MaterialWriteOffLines", await db.MaterialWriteOffLines.Where(l => l.WriteOffId == id).Select(l => l.Id).ToListAsync(ct));
        plan.AddRange("LineMaterialMovements", await db.LineMaterialMovements.Where(m => m.SourceType == "MaterialWriteOff" && m.SourceId == id).Select(m => m.Id).ToListAsync(ct));
        AddDocs(plan, wo.SaDocumentId);
        if (wo.LineId is { } line && !plan.Has("ProductionLines", line))
        {
            plan.RecalcLines.Add(line);
        }
    }

    private static async Task ExtraAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        if (!plan.Add("ProductionExtras", id))
        {
            return;
        }

        plan.AddRange("ProductionExtraStatusHistory", await db.ProductionExtraStatusHistory.Where(h => h.ExtraId == id).Select(h => h.Id).ToListAsync(ct));
        plan.AddRange("ProductionLineIngredients", await db.ProductionLineIngredients.Where(i => i.ExtraId == id).Select(i => i.Id).ToListAsync(ct));
    }

    private static async Task DestinationAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        plan.Add("DistributionDestinations", id);
        foreach (var d in await db.MealDistributions.Where(d => d.DestinationId == id).Select(d => new { d.Id, d.Number }).ToListAsync(ct))
        {
            plan.Block(Distribution, d.Id, What(Distribution, d.Number), OrderMealsOut);
        }
    }

    private static async Task CategoryAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        plan.Add("MealCategories", id);
        foreach (var m in await db.Meals.Where(m => m.CategoryId == id).Select(m => new { m.Id, m.NameAr }).ToListAsync(ct))
        {
            plan.Block(Meal, m.Id, What(Meal, m.NameAr), OrderMeals);
        }
    }

    private static async Task RecipeVersionAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        if (!plan.Add("RecipeVersions", id))
        {
            return;
        }

        plan.AddRange("RecipeVersionIngredients", await db.RecipeVersionIngredients.Where(i => i.VersionId == id).Select(i => i.Id).ToListAsync(ct));
        foreach (var line in await db.ProductionLines.Where(l => l.RecipeVersionId == id).Select(l => new { l.Id, l.Number }).ToListAsync(ct))
        {
            plan.Block(Line, line.Id, What(Line, line.Number), OrderLines);
        }
    }

    private static async Task MealAsync(KitchenDbContext db, DeletePlan plan, Guid id, CancellationToken ct)
    {
        plan.Add("Meals", id);
        foreach (var d in await db.MealDistributionLines.Where(l => l.MealId == id)
            .Join(db.MealDistributions, l => l.DistributionId, d => d.Id, (l, d) => new { d.Id, d.Number }).Distinct().ToListAsync(ct))
        {
            plan.Block(Distribution, d.Id, What(Distribution, d.Number), OrderMealsOut);
        }

        foreach (var line in await db.ProductionLines.Where(l => l.MealId == id).Select(l => new { l.Id, l.Number }).ToListAsync(ct))
        {
            plan.Block(Line, line.Id, What(Line, line.Number), OrderLines);
        }

        foreach (Guid v in await db.RecipeVersions.Where(v => v.MealId == id).Select(v => v.Id).ToListAsync(ct))
        {
            await RecipeVersionAsync(db, plan, v, ct);
        }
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
