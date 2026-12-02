using BuildingBlocks.Outbox;
using Finance.Contracts.Events;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts.Deletion;
using Kitchen.Domain.Deletion;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Kitchen.Infrastructure.Planning;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Kitchen.Infrastructure.Deletion;

/// <summary>What an executed delete leaves for the caller: the lines still closed whose card must be frozen again.</summary>
internal sealed record DeleteOutcome(DeletionLog Log, IReadOnlyList<Guid> RefreezeLines, IReadOnlyList<string> CancelledDocuments);

/// <summary>
/// KV2-K9 (ADR-KV2-2, plan §C.4, BRD §19): the ONE delete engine for kitchen rows. Preview = the plan + the V3 documents + blockers.
/// Execute (one transaction, under the caller's kitchen-row and readiness locks; the other kitchens of the plan are locked here in id
/// order): re-plan and compare the token → blockers → JSON snapshot of every row → cancel the V3 documents (stock coming back first)
/// → servings back to their batches → rows deleted leaves first (<c>kit.purge_rows</c> for the insert-only tables) → recalculation
/// (lines' produced and status, plan figures via <see cref="PlanEvaluator"/>, readiness, season snapshots stale) → <see cref="DeletionLog"/>.
/// Inventory ledger rows are never deleted - the documents are cancelled (exact reversals at the original rates).
/// <para><b>AMS0002 (Kitchen non-handler list):</b> runs only for a root the caller loaded through its kitchen gate.</para>
/// </summary>
#pragma warning disable AMS0002 // see the class doc
internal static class KitchenDeleteEngine
{
    public static async Task<DeletePreview> PreviewAsync(KitchenDbContext db, IKitchenStockPosting stock, DeletePlan plan, CancellationToken ct)
    {
        IReadOnlyList<KitchenDocInfo> docs = await stock.GetDocumentsAsync([.. plan.InvDocs], ct);
        List<DeleteBlocker> blockers = await BlockersAsync(db, stock, plan, ct);
        bool closed = await db.Seasons.AnyAsync(s => plan.Seasons.Contains(s.Id) && s.Status == SeasonStatus.Closed, ct);
        List<string> recalc = [];
        if (plan.RecalcLines.Count > 0)
        {
            recalc.Add("LineMaterialsAndProduced");
        }

        if (plan.RecalcPlans.Count > 0 || plan.UnplanLines.Count > 0)
        {
            recalc.Add("PlanFigures");
        }

        if (plan.Kitchens.Count > 0)
        {
            recalc.Add("Readiness");
        }

        if (closed)
        {
            recalc.Add("SeasonSnapshotStale");
        }

        return new DeletePreview(
            plan.Entity, plan.EntityId, plan.Number, plan.Token, plan.Cascades, plan.WithEffects, closed, plan.RowCount,
            [.. plan.Rows.Where(kv => kv.Value.Count > 0).OrderBy(kv => Array.IndexOf(DeletePlan.Order, kv.Key)).Select(kv => new DeleteRowGroup(kv.Key, kv.Value.Count))],
            [.. docs.OrderBy(d => d.Number, StringComparer.Ordinal).Select(d => new DeleteInvDoc(d.DocumentId, d.Number, d.DocType, d.Status))],
            plan.BatchRestores.Values.Sum(), recalc, blockers, plan.Notes);
    }

    /// <summary>§19.3: reversing the plan's documents (all of them together) would take out of a warehouse more than it holds.</summary>
    private static async Task<List<DeleteBlocker>> BlockersAsync(KitchenDbContext db, IKitchenStockPosting stock, DeletePlan plan, CancellationToken ct)
    {
        IReadOnlyList<KitchenCancelBlocker> raw = await stock.PreviewCancelAsync([.. plan.InvDocs], ct);
        if (raw.Count == 0)
        {
            return [];
        }

        List<Guid> items = [.. raw.Select(b => b.ItemId).Distinct()];
        var names = (await stock.GetItemsAsync(items, ct)).ToDictionary(i => i.ItemId, i => i.NameAr);
        HashSet<Guid> planLines = plan.Rows.GetValueOrDefault("ProductionLines") ?? [];
        var users = await db.LineMaterialMovements.AsNoTracking()
            .Where(m => items.Contains(m.ItemId) && m.Kind == LineMaterialKind.Consumed && !planLines.Contains(m.LineId))
            .Join(db.ProductionLines, m => m.LineId, l => l.Id, (m, l) => new { m.ItemId, l.Number, m.AtUtc })
            .ToListAsync(ct);
        return [.. raw.Select(b => new DeleteBlocker(
            "Delete.StockUsedElsewhere", b.Number, b.ItemId, names.GetValueOrDefault(b.ItemId), b.Needed, b.Available,
            users.Where(u => u.ItemId == b.ItemId).OrderByDescending(u => u.AtUtc).Select(u => u.Number).FirstOrDefault()))];
    }

    public static async Task<Result<DeleteOutcome>> ExecuteAsync(
        KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, DeletePlan plan, string reason, Guid? employeeId, DateTime nowUtc,
        CancellationToken ct)
    {
        foreach (Guid kitchen in plan.Kitchens.Where(k => k != Guid.Empty).Order())
        {
            await KitchenReadinessLock.AcquireAsync(db, kitchen, ct);
        }

        List<DeleteBlocker> blockers = await BlockersAsync(db, stock, plan, ct);
        if (blockers.Count > 0)
        {
            DeleteBlocker b = blockers[0];
            return DeleteErrors.StockUsedElsewhere with { Args = [b.LineNumber ?? b.DocumentNumber ?? "?"] };
        }

        string snapshot = await SnapshotAsync(db, plan, ct);
        IReadOnlyList<KitchenDocInfo> docs = await stock.GetDocumentsAsync([.. plan.InvDocs], ct);
        List<string> cancelled = [];
        string why = $"حذف {plan.Number ?? plan.Entity}: {reason.Trim()}";
        foreach (KitchenDocInfo doc in docs.OrderBy(CancelOrder).ThenBy(d => d.Number, StringComparer.Ordinal))
        {
            if (doc.Status == "Cancelled")
            {
                continue;
            }

            Result done = await stock.CancelAsync(db, doc.DocumentId, why.Length > 450 ? why[..450] : why, ct);
            if (done.IsFailure)
            {
                return done.Error;
            }

            cancelled.Add(doc.Number);
        }

        // KOC: every live other cost that goes with this delete cancels its Kitchen-fund draft (Finance refuses nothing here -
        // an approved payment is flagged for review, never reversed).
        HashSet<Guid> costIds = plan.Rows.GetValueOrDefault("ProductionRequestOtherCosts") ?? [];
        if (costIds.Count > 0)
        {
            var costs = await db.ProductionRequestOtherCosts.AsNoTracking()
                .Where(c => costIds.Contains(c.Id) && c.RemovedAtUtc == null)
                .Join(db.ProductionRequests, c => c.RequestId, r => r.Id, (c, r) => new { c.Id, c.ExpenseId, r.Number })
                .ToListAsync(ct);
            foreach (var c in costs)
            {
                db.Outbox().Enqueue(new KitchenOtherCostRemoved(Guid.CreateVersion7(), new DateTimeOffset(nowUtc, TimeSpan.Zero), c.Id, c.ExpenseId, c.Number,
                    why.Length > 450 ? why[..450] : why));
            }

            // The outbox rows are tracked entities: save them now, before the ChangeTracker.Clear() below drops them.
            await db.SaveChangesAsync(ct);
        }

        foreach ((Guid batch, int qty) in plan.BatchRestores)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE kit.\"MealBatches\" SET \"RemainingQty\" = \"RemainingQty\" + {qty} WHERE \"Id\" = {batch}", ct);
        }

        await UpdateAsync(db, "ProductionLines", "\"OperationalPlanId\" = NULL", "Id", plan.UnplanLines, ct);
        await UpdateAsync(db, "MealDistributions", "\"DestinationId\" = NULL", "DestinationId", plan.ClearDestinations, ct);
        await UpdateAsync(db, "Meals", "\"CategoryId\" = NULL", "CategoryId", plan.ClearCategories, ct);
        await UpdateAsync(db, "SeasonMealPlans", "\"Target\" = NULL, \"IsAuto\" = true", "Id", plan.ResetMealPlans, ct);

        foreach (string table in DeletePlan.Order)
        {
            if (table == "KitchenStaff")
            {
                if (plan.StaffOfKitchens.Count > 0)
                {
                    await db.Database.ExecuteSqlRawAsync("DELETE FROM kit.\"KitchenStaff\" WHERE \"KitchenId\" = ANY(@p0)", [Ids(plan.StaffOfKitchens)], ct);
                }

                continue;
            }

            if (!plan.Rows.TryGetValue(table, out HashSet<Guid>? ids) || ids.Count == 0)
            {
                continue;
            }

            if (DeletePlan.Purged.Contains(table))
            {
                await db.Database.ExecuteSqlRawAsync("SELECT kit.purge_rows(@p0, @p1)", [new NpgsqlParameter("p0", table), Ids(ids, "p1")], ct);
            }
            else
            {
                string sql = "DELETE FROM kit." + Table(table) + " WHERE \"Id\" = ANY(@p0)";
                await db.Database.ExecuteSqlRawAsync(sql, [Ids(ids)], ct);
            }
        }

        db.ChangeTracker.Clear();
        List<Guid> refreeze = await RecalculateLinesAsync(db, plan, ct);
        await db.SaveChangesAsync(ct);
        await PlanEvaluator.ReevaluateAsync(db, [.. plan.RecalcPlans.Where(p => !plan.Has("OperationalPlans", p))], employeeId, nowUtc, ct);
        await db.Database.ExecuteSqlRawAsync(
            "UPDATE kit.\"SeasonReportSnapshots\" SET \"IsStale\" = true WHERE \"SeasonId\" = ANY(@p0)", [Ids(plan.Seasons)], ct);
        await db.SaveChangesAsync(ct);
        foreach (Guid kitchen in plan.Kitchens.Where(k => k != Guid.Empty && !plan.Has("Kitchens", k)).Order())
        {
            await LineReadiness.RefreshAsync(db, stock, purchaseOrders, kitchen, ct);
        }

        Result<DeletionLog> log = DeletionLog.Record(
            plan.KitchenId, plan.SeasonId is { } s && !plan.Has("Seasons", s) ? s : null, plan.Entity, plan.EntityId, plan.Number, reason, snapshot,
            cancelled.Count == 0 ? null : string.Join(", ", cancelled), plan.RowCount, employeeId, nowUtc);
        if (log.IsFailure)
        {
            return log.Error;
        }

        db.DeletionLog.Add(log.Value!);
        await db.SaveChangesAsync(ct);
        return new DeleteOutcome(log.Value!, refreeze, cancelled);
    }

    /// <summary>Documents that put stock back into the store first (a run's SI / SA, a write-off), then returns, then transfers in.</summary>
    private static int CancelOrder(KitchenDocInfo d) => d.DocType switch
    {
        "StockIssue" => 0,
        "StockAdjustment" => 1,
        // KV2-RV (13): every return out of the store (a line's close-out return too) is undone before the transfer that brought
        // the stock in - otherwise the transfer's reversal finds the store short.
        "StockTransfer" when d.ExternalRefType == "KitchenReturn" => 2,
        _ => 3,
    };

    /// <summary>§19.1 step 4: every deleted row as JSON, per table.</summary>
    private static async Task<string> SnapshotAsync(KitchenDbContext db, DeletePlan plan, CancellationToken ct)
    {
        List<string> parts = [];
        foreach (string table in DeletePlan.Order)
        {
            string? json = null;
            if (table == "KitchenStaff" && plan.StaffOfKitchens.Count > 0)
            {
                json = await db.Database.SqlQueryRaw<string>(
                    "SELECT coalesce(json_agg(row_to_json(t)), '[]'::json)::text AS \"Value\" FROM kit.\"KitchenStaff\" t WHERE t.\"KitchenId\" = ANY(@p0)",
                    Ids(plan.StaffOfKitchens)).FirstAsync(ct);
            }
            else if (plan.Rows.TryGetValue(table, out HashSet<Guid>? ids) && ids.Count > 0)
            {
                string sql = "SELECT coalesce(json_agg(row_to_json(t)), '[]'::json)::text AS \"Value\" FROM kit." + Table(table) + " t WHERE t.\"Id\" = ANY(@p0)";
                json = await db.Database.SqlQueryRaw<string>(sql, Ids(ids)).FirstAsync(ct);
            }

            if (json is not null)
            {
                parts.Add($"\"{table}\":{json}");
            }
        }

        return "{" + string.Join(",", parts) + "}";
    }

    private static async Task UpdateAsync(KitchenDbContext db, string table, string set, string keyColumn, HashSet<Guid> ids, CancellationToken ct)
    {
        if (ids.Count > 0)
        {
            string sql = "UPDATE kit." + Table(table) + " SET " + set + " WHERE \"" + keyColumn + "\" = ANY(@p0)";
            await db.Database.ExecuteSqlRawAsync(sql, [Ids(ids)], ct);
        }
    }

    /// <summary>PR-8: a line that lost runs takes their servings back and reopens when it no longer reaches its plan; its card is
    /// re-frozen by the caller if it stays closed.</summary>
    private static async Task<List<Guid>> RecalculateLinesAsync(KitchenDbContext db, DeletePlan plan, CancellationToken ct)
    {
        List<Guid> refreeze = [];
        List<Guid> ids = [.. plan.RecalcLines.Where(l => !plan.Has("ProductionLines", l))];
        List<ProductionLine> lines = await db.ProductionLines.Where(l => ids.Contains(l.Id)).ToListAsync(ct);
        // KZ review: every line's remaining runs in one query (was one query per line).
        var runsByLine = (await db.ProductionRuns.Where(r => ids.Contains(r.LineId)).Select(r => new { r.LineId, r.Servings, r.EndAtUtc }).ToListAsync(ct))
            .ToLookup(r => r.LineId);
        foreach (ProductionLine line in lines)
        {
            var runs = runsByLine[line.Id].ToList();
            int produced = runs.Sum(r => r.Servings);
            line.RunRemoved(line.ProducedServings - produced, runs.Count, runs.Count == 0 ? null : runs.Min(r => r.EndAtUtc), runs.Count == 0 ? null : runs.Max(r => r.EndAtUtc));
            if (line.Status is ProductionLineStatus.Produced or ProductionLineStatus.ToClose && line.ProducedServings < line.PlannedServings)
            {
                line.Reopen(runs.Count > 0 ? ProductionLineStatus.PartiallyProduced : ProductionLineStatus.AwaitingMaterials);
            }
            else if (line.Status == ProductionLineStatus.PartiallyProduced && runs.Count == 0)
            {
                line.ChangeStatus(ProductionLineStatus.AwaitingMaterials, null, bySystem: true);
            }

            if (line.Status is ProductionLineStatus.Produced or ProductionLineStatus.ClosedShort)
            {
                refreeze.Add(line.Id);
            }
        }

        return refreeze;
    }

    /// <summary>Only a table of the fixed <see cref="DeletePlan.Order"/> list ever reaches SQL text (the SET / key columns are
    /// literals of this class) - nothing from a request.</summary>
    private static string Table(string table) =>
        Array.IndexOf(DeletePlan.Order, table) >= 0 ? "\"" + table + "\"" : throw new ArgumentOutOfRangeException(nameof(table));

    private static NpgsqlParameter Ids(IEnumerable<Guid> ids, string name = "p0") => new(name, ids.ToArray());
}
#pragma warning restore AMS0002
