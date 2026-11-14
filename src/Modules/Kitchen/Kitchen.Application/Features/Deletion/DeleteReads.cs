using BuildingBlocks;
using BuildingBlocks.Messaging;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts;
using Kitchen.Contracts.Deletion;
using Kitchen.Domain.Errors;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Deletion;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Deletion;

internal static class DeleteRules
{
    public static readonly Error NotFound = Error.NotFound("Delete.NotFound", "The record to delete was not found.");

    /// <summary>KZ review: every kitchen whose rows a delete would touch (a master record - meal, recipe version, category,
    /// destination - cascades across kitchens). Read from the planned rows themselves, one query per kitchen-bearing table.</summary>
#pragma warning disable AMS0002 // the ids come from the delete plan; only kitchen ids leave - the caller then scope-checks each one
    public static async Task<HashSet<Guid>> TouchedKitchensAsync(KitchenDbContext db, DeletePlan plan, CancellationToken ct)
    {
        HashSet<Guid> kitchens = [.. plan.Kitchens.Where(k => k != Guid.Empty)];
        Guid[] Ids(string table) => plan.Rows.TryGetValue(table, out HashSet<Guid>? ids) ? [.. ids] : [];
        async Task Add<T>(IQueryable<T> rows, Func<IQueryable<T>, Guid[], IQueryable<Guid>> select, string table)
        {
            Guid[] ids = Ids(table);
            if (ids.Length > 0)
            {
                kitchens.UnionWith(await select(rows, ids).Distinct().ToListAsync(ct));
            }
        }

        await Add(db.ProductionRequests, (q, ids) => q.Where(x => ids.Contains(x.Id)).Select(x => x.KitchenId), "ProductionRequests");
        await Add(db.ProductionLines, (q, ids) => q.Where(x => ids.Contains(x.Id)).Select(x => x.KitchenId), "ProductionLines");
        await Add(db.ProductionRuns, (q, ids) => q.Where(x => ids.Contains(x.Id)).Select(x => x.KitchenId), "ProductionRuns");
        await Add(db.MaterialRequests, (q, ids) => q.Where(x => ids.Contains(x.Id)).Select(x => x.KitchenId), "MaterialRequests");
        await Add(db.KitchenReturns, (q, ids) => q.Where(x => ids.Contains(x.Id)).Select(x => x.KitchenId), "KitchenReturns");
        await Add(db.MaterialWriteOffs, (q, ids) => q.Where(x => ids.Contains(x.Id)).Select(x => x.KitchenId), "MaterialWriteOffs");
        await Add(db.ProductionExtras, (q, ids) => q.Where(x => ids.Contains(x.Id)).Select(x => x.KitchenId), "ProductionExtras");
        await Add(db.MealBatches, (q, ids) => q.Where(x => ids.Contains(x.Id)).Select(x => x.KitchenId), "MealBatches");
        await Add(db.MealDistributions, (q, ids) => q.Where(x => ids.Contains(x.Id)).Select(x => x.KitchenId), "MealDistributions");
        await Add(db.MealWaste, (q, ids) => q.Where(x => ids.Contains(x.Id)).Select(x => x.KitchenId), "MealWaste");
        await Add(db.OperationalPlans, (q, ids) => q.Where(x => ids.Contains(x.Id)).Select(x => x.KitchenId), "OperationalPlans");
        await Add(db.SeasonMealPlans, (q, ids) => q.Where(x => ids.Contains(x.Id)).Select(x => x.KitchenId), "SeasonMealPlans");
        await Add(db.Seasons, (q, ids) => q.Where(x => ids.Contains(x.Id)).Select(x => x.KitchenId), "Seasons");
        return kitchens;
    }
#pragma warning restore AMS0002

    /// <summary>KZ review (403 before 404 / 409): a delete - or its preview - must not reach a kitchen the caller can't operate
    /// (<paramref name="write"/>) or see. The root's own kitchen was checked first (404); any OTHER kitchen it cascades into is 403.</summary>
    public static async Task<Result> EnsureCascadeInScopeAsync(KitchenDbContext db, IKitchenContext ctx, DeletePlan plan, bool write, CancellationToken ct)
    {
        foreach (Guid kitchen in (await TouchedKitchensAsync(db, plan, ct)).Where(k => k != plan.KitchenId).Order())
        {
            Result scope = write
                ? await KitchenScopeGuard.EnsureKitchenWritableAsync(db, ctx, kitchen, ct, allowInactive: true)
                : await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, ctx, kitchen, ct);
            if (scope.IsFailure)
            {
                return Result.Failure(DeleteErrors.OutsideScope);
            }
        }

        return Result.Success();
    }
}

/// <summary>§19.1 step 1: the preview of a delete - only for a root in the caller's kitchen scope (404 otherwise).</summary>
internal sealed class GetDeletePreviewHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock)
    : IQueryHandler<GetDeletePreviewQuery, DeletePreview>
{
    public async Task<Result<DeletePreview>> HandleAsync(GetDeletePreviewQuery query, CancellationToken ct = default)
    {
        DeletePlan? plan = await KitchenDeletePlanner.PlanAsync(db, query.Entity, query.Id, ct);
        if (plan is null)
        {
            return DeleteRules.NotFound;
        }

        if (plan.KitchenId != Guid.Empty)
        {
            Result scope = await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, kitchenContext, plan.KitchenId, ct);
            if (scope.IsFailure)
            {
                return scope.Error;
            }
        }

        Result cascade = await DeleteRules.EnsureCascadeInScopeAsync(db, kitchenContext, plan, write: false, ct);
        if (cascade.IsFailure)
        {
            return cascade.Error;
        }

        return await KitchenDeleteEngine.PreviewAsync(db, stock, plan, ct);
    }
}

internal sealed class GetDeletionLogHandler(KitchenDbContext db, IKitchenContext kitchenContext) : IQueryHandler<GetDeletionLogQuery, IReadOnlyList<DeletionLogItem>>
{
    public async Task<Result<IReadOnlyList<DeletionLogItem>>> HandleAsync(GetDeletionLogQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Deletion.DeletionLog> rows = db.DeletionLog.ApplyKitchenScope(kitchenContext).AsNoTracking();
        rows = query.KitchenId is { } k ? rows.Where(r => r.KitchenId == k) : rows;
        rows = query.Entity is { } e ? rows.Where(r => r.Entity == e) : rows;
        rows = query.EntityId is { } id ? rows.Where(r => r.EntityId == id) : rows;
        return await rows.OrderByDescending(r => r.AtUtc).ThenByDescending(r => r.Id).Take(500)
            .Select(r => new DeletionLogItem(r.Id, r.KitchenId, r.SeasonId, r.Entity, r.EntityId, r.Number, r.Reason, r.CancelledInvDocs, r.RowCount, r.EmployeeId, r.AtUtc))
            .ToListAsync(ct);
    }
}

internal sealed class GetDeletionLogEntryHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser) : IQueryHandler<GetDeletionLogEntryQuery, DeletionLogEntry>
{
    public async Task<Result<DeletionLogEntry>> HandleAsync(GetDeletionLogEntryQuery query, CancellationToken ct = default)
    {
        Domain.Deletion.DeletionLog? r = await db.DeletionLog.ApplyKitchenScope(kitchenContext).AsNoTracking().FirstOrDefaultAsync(x => x.Id == query.Id, ct);
        if (r is null)
        {
            return DeleteRules.NotFound;
        }

        return new DeletionLogEntry(
            new DeletionLogItem(r.Id, r.KitchenId, r.SeasonId, r.Entity, r.EntityId, r.Number, r.Reason, r.CancelledInvDocs, r.RowCount, r.EmployeeId, r.AtUtc),
            currentUser.HasPermission(KitchenPermissions.Costing.View) ? r.SnapshotJson : null); // KZ review: the raw rows carry costs
    }
}
