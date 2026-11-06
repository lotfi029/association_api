using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Allocation;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Distribution;
using Inventory.Domain;
using Inventory.Domain.Batches;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Warehouses;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Inventory.Infrastructure.Settings;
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
/// <b>N9 update:</b> item 8 (proof required) reads the real <c>Inventory.RequireDistributionProof</c>
/// setting (<see cref="InventorySettingsReader"/>). BS-A1: item 9 (the need entitlement guard), the
/// need attach, the need locks and the override path went with the Needs feature.
/// </para>
/// </summary>
internal sealed class ConfirmDistributionHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider,
    IFamilyDirectory beneficiaryDirectory)
    : ICommandHandler<ConfirmDistributionCommand>
{
    public async Task<Result> HandleAsync(ConfirmDistributionCommand command, CancellationToken ct = default)
    {
        Domain.Distribution.Distribution? distribution = await db.Distributions.FirstOrDefaultAsync(d => d.Id == command.Id, ct);
        if (distribution is null)
        {
            return Result.Failure(DistributionErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, distribution.WarehouseId, ct);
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

        // LR-FIX-1 (D12): a line added before the product became lendable is refused here too.
        if (await LendableStockGap.AnyLendableAsync(db, [.. items.Select(i => i.ProductId)], ct))
        {
            return Result.Failure(ProductErrors.IsLendable);
        }

        // #1 Beneficiary Active. split-sup-ben Phase 4: Beneficiary now lives in its own
        // module/schema - read through IFamilyDirectory rather than a direct
        // db.Beneficiaries query.
        IReadOnlyList<FamilyRef> beneficiaries = await beneficiaryDirectory.GetAsync([distribution.FamilyId], ct);
        FamilyRef? beneficiary = beneficiaries.Count > 0 ? beneficiaries[0] : null;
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
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        if (distribution.DistributionDate > today)
        {
            return Result.Failure(DistributionErrors.DateInFuture);
        }

        // #8 Proof of receipt, where required.
        bool requireProof = await InventorySettingsReader.GetBoolAsync(db, SettingKeys.RequireDistributionProof, false, ct);
        if (requireProof && distribution.ProofFileId is null)
        {
            return Result.Failure(DistributionErrors.ProofRequired);
        }

        // INV-FIX-7/R2, extracted by DS-A into DistributionReallocator (shared with the header-change
        // path): FEFO re-run against CURRENT stock per product, now through the distribution's source
        // (A10) - an overridden line from another source, or too little from the source, fails here.
        Result reallocation = await DistributionReallocator.ReallocateAsync(db, warehouseContext, distribution, items, distribution.DistributionDate, ct);
        if (reallocation.IsFailure)
        {
            return reallocation;
        }

        // #4/#5: sufficient stock and no expired batch, re-verified fresh, aggregated per
        // (ProductId, BatchId) rather than per line (INV-FIX-7/R2) - more than one line can now
        // draw from the same batch (an overridden line alongside a reallocated one), and checking each line against available stock in
        // isolation could let two lines that individually fit but together exceed it pass
        // silently.
        foreach (IGrouping<(Guid ProductId, Guid BatchId), Domain.Distribution.DistributionItem> batchGroup in
            items.GroupBy(i => (i.ProductId, i.BatchId)))
        {
            ProductBatch? batch = await db.ProductBatches.FirstOrDefaultAsync(b => b.Id == batchGroup.Key.BatchId, ct);
            if (batch is null)
            {
                return Result.Failure(DistributionErrors.BatchNotFound);
            }

            if (batch.ExpiryDate is { } expiry && expiry < distribution.DistributionDate)
            {
                return Result.Failure(DistributionErrors.BatchExpired);
            }

            decimal available = await db.Stock
                .Where(s => s.ProductId == batchGroup.Key.ProductId && s.WarehouseId == distribution.WarehouseId && s.BatchId == batchGroup.Key.BatchId)
                .Select(s => s.Quantity)
                .FirstOrDefaultAsync(ct);

            decimal requested = batchGroup.Sum(i => i.Quantity);
            if (available < requested)
            {
                return Result.Failure(DistributionErrors.InsufficientStock);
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

        distribution.Confirm();

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
