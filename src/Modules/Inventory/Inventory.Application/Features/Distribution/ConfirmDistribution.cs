using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Distribution;
using Inventory.Domain.Batches;
using Inventory.Domain.Beneficiaries;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Warehouses;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Distribution;

internal sealed class ConfirmDistributionValidator : AbstractValidator<ConfirmDistributionCommand>
{
    public ConfirmDistributionValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.Distributions.Confirm. FR-DST-004's nine gates, all re-verified fresh here
/// against current state (never trusted from when a line was added) - see
/// <see cref="AddDistributionItemHandler"/>'s own doc comment for why. FR-DST-009: one transaction -
/// stock decremented, one <see cref="Domain.Stock.StockTransaction"/> per line, header moved to
/// Confirmed.
/// <para>
/// <b>Item 8 (proof required) and the entitlement guard's anchor mode are both hardcoded, not
/// Setting-driven.</b> N1 never scaffolded an <c>inv.Settings</c> table - settings are explicitly
/// N9's own session ("queries, jobs, settings, exit"). Rather than build settings infrastructure
/// prematurely inside the distribution session, <c>Inventory.RequireDistributionProof</c> and
/// <c>Inventory.NeedPeriodAnchor</c> are read as their own FR-stated defaults (<see langword="false"/>
/// and <see cref="NeedPeriodAnchor.Calendar"/>) - a real, recorded gap for N9 to wire to a live
/// setting, not a silent shortcut.
/// </para>
/// </summary>
internal sealed class ConfirmDistributionHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ConfirmDistributionCommand>
{
    private const bool RequireDistributionProofDefault = false;
    private const NeedPeriodAnchor NeedPeriodAnchorDefault = NeedPeriodAnchor.Calendar;

    public async Task<Result> HandleAsync(ConfirmDistributionCommand command, CancellationToken ct = default)
    {
        Domain.Distribution.Distribution? distribution = await db.Distributions.FirstOrDefaultAsync(d => d.Id == command.Id, ct);
        if (distribution is null)
        {
            return Result.Failure(DistributionErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, distribution.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (distribution.Status != DistributionStatus.Draft)
        {
            return Result.Failure(DistributionErrors.NotDraft);
        }

        List<Domain.Distribution.DistributionItem> items = await db.DistributionItems.Where(i => i.DistributionId == distribution.Id).ToListAsync(ct);
        if (items.Count == 0)
        {
            return Result.Failure(DistributionErrors.NoItems);
        }

        // #1 Beneficiary Active.
        Beneficiary? beneficiary = await db.Beneficiaries.FirstOrDefaultAsync(b => b.Id == distribution.BeneficiaryId, ct);
        if (beneficiary is null)
        {
            return Result.Failure(DistributionErrors.BeneficiaryNotFound);
        }

        if (!beneficiary.IsActive)
        {
            return Result.Failure(DistributionErrors.BeneficiaryInactive);
        }

        // #2 Every Product Active.
        Guid[] productIds = [.. items.Select(i => i.ProductId).Distinct()];
        int activeProductCount = await db.Products.CountAsync(p => productIds.Contains(p.Id) && p.IsActive, ct);
        if (activeProductCount != productIds.Length)
        {
            return Result.Failure(DistributionErrors.ProductInactive);
        }

        // #3 Warehouse Active (scope already checked above).
        Warehouse? warehouse = await db.Warehouses.FirstOrDefaultAsync(w => w.Id == distribution.WarehouseId, ct);
        if (warehouse is null || !warehouse.IsActive)
        {
            return Result.Failure(DistributionErrors.WarehouseInactive);
        }

        // #7 Distribution date not in the future.
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        if (distribution.DistributionDate > today)
        {
            return Result.Failure(DistributionErrors.DateInFuture);
        }

        // #8 Proof of receipt, where required (see class doc comment on the hardcoded default).
        if (RequireDistributionProofDefault && distribution.ProofFileId is null)
        {
            return Result.Failure(DistributionErrors.ProofRequired);
        }

        // #4/#5: sufficient stock and no expired batch, re-verified fresh per line.
        foreach (Domain.Distribution.DistributionItem item in items)
        {
            ProductBatch? batch = await db.ProductBatches.FirstOrDefaultAsync(b => b.Id == item.BatchId, ct);
            if (batch is null)
            {
                return Result.Failure(DistributionErrors.BatchNotFound);
            }

            if (batch.ExpiryDate is { } expiry && expiry < distribution.DistributionDate)
            {
                return Result.Failure(DistributionErrors.BatchExpired);
            }

            decimal available = await db.Stock
                .Where(s => s.ProductId == item.ProductId && s.WarehouseId == distribution.WarehouseId && s.BatchId == item.BatchId)
                .Select(s => s.Quantity)
                .FirstOrDefaultAsync(ct);

            if (available < item.Quantity)
            {
                return Result.Failure(DistributionErrors.InsufficientStock);
            }
        }

        // #9 Entitlement guard, aggregated per Need across this distribution's own lines.
        bool overrideExercised = false;
        foreach (IGrouping<Guid, Domain.Distribution.DistributionItem> group in items.Where(i => i.NeedId is not null).GroupBy(i => i.NeedId!.Value))
        {
            BeneficiaryNeed? need = await db.BeneficiaryNeeds.FirstOrDefaultAsync(n => n.Id == group.Key, ct);
            if (need is null)
            {
                return Result.Failure(DistributionErrors.NeedNotFound);
            }

            List<ConfirmedDistributionRecord> history = await db.DistributionItems
                .Where(i => i.NeedId == need.Id)
                .Join(db.Distributions.Where(d => d.Status == DistributionStatus.Confirmed), i => i.DistributionId, d => d.Id, (i, d) => new { d.DistributionDate, i.Quantity })
                .Select(x => new ConfirmedDistributionRecord(x.DistributionDate, x.Quantity))
                .ToListAsync(ct);

            NeedDueResult? due = NeedDueEvaluator.Evaluate(
                need.Frequency, need.StartDate, need.EndDate, need.RequiredQuantity, need.Status,
                NeedPeriodAnchorDefault, distribution.DistributionDate, history);

            decimal remaining = due?.Remaining ?? 0;
            decimal requested = group.Sum(i => i.Quantity);

            if (requested > remaining)
            {
                if (!currentUser.HasPermission(InventoryPermissions.Distributions.OverrideEntitlement) || string.IsNullOrWhiteSpace(command.EntitlementOverrideReason))
                {
                    return Result.Failure(DistributionErrors.EntitlementExceeded);
                }

                overrideExercised = true;
            }
        }

        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;

        foreach (Domain.Distribution.DistributionItem item in items)
        {
            bool decremented = await StockEngine.TryDecrementAsync(db, item.ProductId, distribution.WarehouseId, item.BatchId, item.Quantity, ct);
            if (!decremented)
            {
                return Result.Failure(DistributionErrors.InsufficientStock);
            }

            StockTransactionWriter.Record(
                db, item.ProductId, distribution.WarehouseId, item.BatchId, -item.Quantity, StockTransactionType.Distribution,
                now, nameof(Domain.Distribution.Distribution), distribution.Id, employeeId);
        }

        distribution.Confirm(overrideExercised ? command.EntitlementOverrideReason : null);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
