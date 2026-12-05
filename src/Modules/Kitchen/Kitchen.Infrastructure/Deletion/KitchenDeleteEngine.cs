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
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Kitchen.Infrastructure.Deletion;

/// <summary>What an executed delete leaves for the caller: the lines still closed whose card must be frozen again.</summary>
internal sealed record DeleteOutcome(DeletionLog Log, IReadOnlyList<Guid> RefreezeLines, IReadOnlyList<string> CancelledDocuments);

/// <summary>
/// KV2-K9 (ADR-KV2-2, plan §C.4, BRD §19) + D11 (production without kitchens): the ONE delete engine for kitchen rows. No cascade:
/// a row that other records depend on is refused (409 <c>Delete.HasDependents</c>, naming each blocker and the delete order).
/// Preview = the plan + the V3 documents + blockers. Execute (one transaction, under the global readiness lock): re-plan and compare
/// the token → blockers → JSON snapshot of the row and its own parts → cancel its V3 documents (stock coming back first) → servings
/// back to their batches → rows deleted leaves first (<c>kit.purge_rows</c> for the insert-only tables) → recalculation (lines'
/// produced and status, readiness) → <see cref="DeletionLog"/>. Inventory ledger rows are never deleted - the documents are
/// cancelled (exact reversals at the original rates).
/// <para><b>AMS0002 (Kitchen non-handler list):</b> runs only for a root the caller loaded through its kitchen gate.</para>
/// </summary>
#pragma warning disable AMS0002 // see the class doc
internal static class KitchenDeleteEngine
{
    public static async Task<DeletePreview> PreviewAsync(KitchenDbContext db, IKitchenStockPosting stock, DeletePlan plan, CancellationToken ct)
    {
        IReadOnlyList<KitchenDocInfo> docs = await stock.GetDocumentsAsync([.. plan.InvDocs], ct);
        List<DeleteBlocker> blockers = [.. DependentBlockers(plan), .. await StockBlockersAsync(db, stock, plan, ct)];
        List<string> recalc = [];
        if (plan.RecalcLines.Count > 0)
        {
            recalc.Add("LineMaterialsAndProduced");
        }

        if (plan.RowCount > 0)
        {
            recalc.Add("Readiness");
        }

        return new DeletePreview(
            plan.Entity, plan.EntityId, plan.Number, plan.Token, plan.RowCount,
            [.. plan.Rows.Where(kv => kv.Value.Count > 0).OrderBy(kv => Array.IndexOf(DeletePlan.Order, kv.Key)).Select(kv => new DeleteRowGroup(kv.Key, kv.Value.Count))],
            [.. docs.OrderBy(d => d.Number, StringComparer.Ordinal).Select(d => new DeleteInvDoc(d.DocumentId, d.Number, d.DocType, d.Status))],
            plan.BatchRestores.Values.Sum(), recalc, blockers, plan.Notes);
    }

    /// <summary>D11: every record that depends on the row, deeper first (the order they must be deleted in).</summary>
    private static IEnumerable<DeleteBlocker> DependentBlockers(DeletePlan plan) =>
        plan.Blockers.OrderBy(b => b.Order).ThenBy(b => b.Label, StringComparer.Ordinal)
            .Select(b => new DeleteBlocker("Delete.HasDependents", b.Label, null, null, null, null, null, b.Entity, b.Id, b.Order));

    /// <summary>§19.3: reversing the plan's documents (all of them together) would take out of a warehouse more than it holds.</summary>
    private static async Task<List<DeleteBlocker>> StockBlockersAsync(KitchenDbContext db, IKitchenStockPosting stock, DeletePlan plan, CancellationToken ct)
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
        await KitchenReadinessLock.AcquireAsync(db, ct);

        if (plan.Blockers.Count > 0)
        {
            List<PlanBlocker> ordered = [.. plan.Blockers.OrderBy(b => b.Order).ThenBy(b => b.Label, StringComparer.Ordinal)];
            string order = string.Join("، ", ordered.Select((b, i) => $"{i + 1}) {b.Label}"));
            return DeleteErrors.HasDependents with
            {
                Args = [KitchenDeletePlanner.What(plan.Entity, plan.Number), string.Join("، ", ordered.Select(b => b.Label)), order],
            };
        }

        List<DeleteBlocker> blockers = await StockBlockersAsync(db, stock, plan, ct);
        if (blockers.Count > 0)
        {
            DeleteBlocker b = blockers[0];
            return DeleteErrors.StockUsedElsewhere with { Args = [b.LineNumber ?? b.DocumentNumber ?? "?"] };
        }

        string snapshot = await SnapshotAsync(db, plan, ct);
        IReadOnlyList<KitchenDocInfo> docs = await stock.GetDocumentsAsync([.. plan.InvDocs], ct);
        List<string> cancelled = [];
        string why = $"حذف {plan.Number ?? plan.Entity}: {reason.Trim()}";
        string shortWhy = why.Length > 450 ? why[..450] : why;
        foreach (KitchenDocInfo doc in docs.OrderBy(CancelOrder).ThenBy(d => d.Number, StringComparer.Ordinal))
        {
            if (doc.Status == "Cancelled")
            {
                continue;
            }

            Result done = await stock.CancelAsync(db, doc.DocumentId, shortWhy, ct);
            if (done.IsFailure)
            {
                return done.Error;
            }

            cancelled.Add(doc.Number);
        }

        // KOC: every live other cost of a deleted line cancels its fund draft (Finance refuses nothing here - an approved
        // payment is flagged for review, never reversed).
        HashSet<Guid> costIds = plan.Rows.GetValueOrDefault("LineOtherCosts") ?? [];
        if (costIds.Count > 0)
        {
            var costs = await db.LineOtherCosts.AsNoTracking()
                .Where(c => costIds.Contains(c.Id) && c.RemovedAtUtc == null)
                .Join(db.ProductionLines, c => c.LineId, l => l.Id, (c, l) => new { c.Id, c.ExpenseId, l.Number })
                .ToListAsync(ct);
            foreach (var c in costs)
            {
                db.Outbox().Enqueue(new KitchenOtherCostRemoved(Guid.CreateVersion7(), new DateTimeOffset(nowUtc, TimeSpan.Zero), c.Id, c.ExpenseId, c.Number, shortWhy));
            }

            // The outbox rows are tracked entities: save them now, before the ChangeTracker.Clear() below drops them.
            await db.SaveChangesAsync(ct);
        }

        foreach ((Guid batch, int qty) in plan.BatchRestores)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE kit.\"MealBatches\" SET \"RemainingQty\" = \"RemainingQty\" + {qty} WHERE \"Id\" = {batch}", ct);
        }

        foreach (string table in DeletePlan.Order)
        {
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
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, ct);

        Result<DeletionLog> log = DeletionLog.Record(
            plan.Entity, plan.EntityId, plan.Number, reason, snapshot,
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
            if (plan.Rows.TryGetValue(table, out HashSet<Guid>? ids) && ids.Count > 0)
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
