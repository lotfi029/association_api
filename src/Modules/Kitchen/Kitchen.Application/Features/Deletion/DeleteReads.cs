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

internal sealed class GetDeletionLogEntryHandler(KitchenDbContext db, IKitchenContext kitchenContext) : IQueryHandler<GetDeletionLogEntryQuery, DeletionLogEntry>
{
    public async Task<Result<DeletionLogEntry>> HandleAsync(GetDeletionLogEntryQuery query, CancellationToken ct = default)
    {
        Domain.Deletion.DeletionLog? r = await db.DeletionLog.ApplyKitchenScope(kitchenContext).AsNoTracking().FirstOrDefaultAsync(x => x.Id == query.Id, ct);
        if (r is null)
        {
            return DeleteRules.NotFound;
        }

        return new DeletionLogEntry(
            new DeletionLogItem(r.Id, r.KitchenId, r.SeasonId, r.Entity, r.EntityId, r.Number, r.Reason, r.CancelledInvDocs, r.RowCount, r.EmployeeId, r.AtUtc), r.SnapshotJson);
    }
}
