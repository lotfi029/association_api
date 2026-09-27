using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Allocation;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Distribution;
using Inventory.Domain.Distribution;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Products;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Distribution;

internal sealed class AddDistributionItemValidator : AbstractValidator<AddDistributionItemCommand>
{
    public AddDistributionItemValidator()
    {
        RuleFor(c => c.DistributionId).NotEmpty();
        RuleFor(c => c.ProductId).NotEmpty();
        RuleFor(c => c.Quantity).GreaterThan(0);
    }
}

/// <summary>Inventory.Distributions.Update (line management is part of editing a Draft).
/// FR-BAT-003: the batch(es) to draw from are decided HERE, at add-time - via FEFO
/// (<see cref="BatchAllocator"/>) against currently available stock, or via an explicit
/// <see cref="AddDistributionItemCommand.OverrideBatchId"/> (<c>Inventory.Batches.OverrideAllocation</c>).
/// One user-facing line can become several <c>DistributionItem</c> rows when FEFO must split
/// across batches - all created here, none deferred to confirmation. FR-DST-004's own checks
/// (active beneficiary/product/warehouse, no future date, proof, entitlement) are confirmation-time
/// gates (the FR's own framing) and are re-verified fresh in <c>ConfirmDistributionHandler</c>,
/// not here - state can drift between adding a draft line and confirming.</summary>
internal sealed class AddDistributionItemHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider,
    IBeneficiaryNeedReader needReader)
    : ICommandHandler<AddDistributionItemCommand, IReadOnlyList<Guid>>
{
    public async Task<Result<IReadOnlyList<Guid>>> HandleAsync(AddDistributionItemCommand command, CancellationToken ct = default)
    {
        Domain.Distribution.Distribution? distribution = await db.Distributions.FirstOrDefaultAsync(d => d.Id == command.DistributionId, ct);
        if (distribution is null)
        {
            return Result.Failure<IReadOnlyList<Guid>>(DistributionErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, distribution.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<IReadOnlyList<Guid>>(scope.Error);
        }

        if (distribution.Status != DistributionStatus.Draft)
        {
            return Result.Failure<IReadOnlyList<Guid>>(DistributionErrors.NotDraft);
        }

        Product? product = await db.Products.FirstOrDefaultAsync(p => p.Id == command.ProductId, ct);
        if (product is null)
        {
            return Result.Failure<IReadOnlyList<Guid>>(DistributionErrors.ProductNotFound);
        }

        bool allowsFractions = await db.UnitsOfMeasure
            .Where(u => u.Id == product.UnitOfMeasureId)
            .Select(u => u.AllowsFractions)
            .FirstOrDefaultAsync(ct);

        if (!allowsFractions && command.Quantity != Math.Truncate(command.Quantity))
        {
            return Result.Failure<IReadOnlyList<Guid>>(DistributionErrors.QuantityMustBeInteger);
        }

        if (command.NeedId is { } needId)
        {
            // split-sup-ben Phase 4: BeneficiaryNeed now lives in its own module/schema - read
            // through IBeneficiaryNeedReader rather than a direct db.BeneficiaryNeeds query.
            IReadOnlyList<NeedSnapshot> needs = await needReader.GetAsync([needId], ct);
            NeedSnapshot? need = needs.Count > 0 ? needs[0] : null;
            if (need is null)
            {
                return Result.Failure<IReadOnlyList<Guid>>(DistributionErrors.NeedNotFound);
            }

            if (need.BeneficiaryId != distribution.BeneficiaryId)
            {
                return Result.Failure<IReadOnlyList<Guid>>(DistributionErrors.NeedBeneficiaryMismatch);
            }

            if (need.ProductId != command.ProductId)
            {
                return Result.Failure<IReadOnlyList<Guid>>(DistributionErrors.NeedProductMismatch);
            }
        }

        DateOnly asOf = OrganizationCalendar.Today(timeProvider);
        List<DistributionItem> created;

        if (command.OverrideBatchId is { } overrideBatchId)
        {
            if (!currentUser.HasPermission(InventoryPermissions.Batches.OverrideAllocation))
            {
                return Result.Failure<IReadOnlyList<Guid>>(DistributionErrors.OverrideAllocationNotPermitted);
            }

            var overrideBatch = await db.ProductBatches
                .Where(b => b.Id == overrideBatchId && b.ProductId == command.ProductId)
                .Select(b => new { b.SupplierId })
                .FirstOrDefaultAsync(ct);
            if (overrideBatch is null)
            {
                return Result.Failure<IReadOnlyList<Guid>>(DistributionErrors.BatchNotFound);
            }

            // DS-A (A9): the explicit batch must belong to the distribution's source.
            if (!DistributionSourceFilter.Matches(overrideBatch.SupplierId, distribution.Source, distribution.SourceSupplierId))
            {
                return Result.Failure<IReadOnlyList<Guid>>(DistributionErrors.OverrideBatchNotFromSource);
            }

            var line = DistributionItem.Create(distribution.Id, command.ProductId, overrideBatchId, command.Quantity, command.NeedId, isBatchOverridden: true);
            db.DistributionItems.Add(line);
            created = [line];
        }
        else
        {
            // DS-A (A8): FEFO only among the batches the distribution's source allows.
            List<BatchAllocationCandidate> candidates = await db.Stock
                .Where(s => s.ProductId == command.ProductId && s.WarehouseId == distribution.WarehouseId && s.Quantity > 0)
                .Join(DistributionSourceFilter.Apply(db.ProductBatches, distribution), s => s.BatchId, b => b.Id,
                    (s, b) => new BatchAllocationCandidate(b.Id, b.ExpiryDate, DateOnly.FromDateTime(b.CreatedAtUtc), s.Quantity))
                .ToListAsync(ct);

            AllocationResult allocation = BatchAllocator.Allocate(candidates, command.Quantity, asOf);
            if (!allocation.IsSufficient)
            {
                return Result.Failure<IReadOnlyList<Guid>>(distribution.Source == DistributionSource.Any
                    ? DistributionErrors.InsufficientStock
                    : DistributionErrors.InsufficientStockFromSource);
            }

            created = [.. allocation.Lines.Select(line => DistributionItem.Create(distribution.Id, command.ProductId, line.BatchId, line.Quantity, command.NeedId))];
            db.DistributionItems.AddRange(created);
        }

        // INV-FIX-1/H9: bump the header's own xmin so a Confirm racing this line add sees a concurrency conflict.
        distribution.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success<IReadOnlyList<Guid>>([.. created.Select(i => i.Id)]);
    }
}
