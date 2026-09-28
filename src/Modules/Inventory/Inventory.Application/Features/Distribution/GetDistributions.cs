using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Distribution;
using Inventory.Domain;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Distribution;

/// <summary>INV-FIX-4/M4.</summary>
internal sealed class GetDistributionsValidator : AbstractValidator<GetDistributionsQuery>
{
    public GetDistributionsValidator() =>
        RuleFor(q => q.Status).Must(s => EnumInput.TryParseDefined<DistributionStatus>(s, out _)).When(q => q.Status is not null)
            .WithMessage("'Status' must be a valid distribution status.");
}

internal sealed class GetDistributionsHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetDistributionsQuery, IReadOnlyList<DistributionSummary>>
{
    public async Task<Result<IReadOnlyList<DistributionSummary>>> HandleAsync(GetDistributionsQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Distribution.Distribution> distributions = db.Distributions.ApplyWarehouseScope(warehouseContext)
            .ApplyWarehouseFilter(query.WarehouseId)
            .ApplySupplierFilter(db, query.SupplierId);

        if (query.BeneficiaryId is { } beneficiaryId)
        {
            distributions = distributions.Where(d => d.BeneficiaryId == beneficiaryId);
        }

        if (query.Status is not null && EnumInput.TryParseDefined(query.Status, out DistributionStatus status))
        {
            distributions = distributions.Where(d => d.Status == status);
        }

        List<DistributionSummary> summaries = await distributions
            .OrderByDescending(d => d.DistributionNumber).ThenBy(d => d.Id)
            .Select(d => new DistributionSummary(
                d.Id, d.DistributionNumber, d.BeneficiaryId, d.WarehouseId, d.DistributionDate,
                d.Status.ToString(), d.IssuedByEmployeeId, d.ProofFileId != null, d.Notes, d.Source.ToString(), d.SourceSupplierId))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<DistributionSummary>>(summaries);
    }
}

internal sealed class GetDistributionHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetDistributionQuery, DistributionDetail>
{
    public async Task<Result<DistributionDetail>> HandleAsync(GetDistributionQuery query, CancellationToken ct = default)
    {
        Domain.Distribution.Distribution? distribution = await db.Distributions.FirstOrDefaultAsync(d => d.Id == query.Id, ct);
        if (distribution is null)
        {
            return Result.Failure<DistributionDetail>(DistributionErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, distribution.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<DistributionDetail>(scope.Error);
        }

        List<DistributionItemDetail> items = await db.DistributionItems
            .Where(i => i.DistributionId == distribution.Id)
            .Select(i => new DistributionItemDetail(i.Id, i.ProductId, i.BatchId, i.Quantity, i.NeedId))
            .ToListAsync(ct);

        // B1.2-3: the live Inventory.RequireDistributionProof setting - GetBoolAsync's own
        // bool.TryParse is already case-insensitive for "True"/"true".
        bool requiresProof = await InventorySettingsReader.GetBoolAsync(db, SettingKeys.RequireDistributionProof, false, ct);

        return Result.Success(new DistributionDetail(
            distribution.Id, distribution.DistributionNumber, distribution.BeneficiaryId, distribution.WarehouseId, distribution.DistributionDate,
            distribution.Status.ToString(), distribution.IssuedByEmployeeId, distribution.ProofFileId, distribution.EntitlementOverrideReason,
            distribution.CancelReason, distribution.Notes, items, requiresProof, distribution.Source.ToString(), distribution.SourceSupplierId));
    }
}

/// <summary>FR-DST-011. Deliberately unscoped by warehouse - a beneficiary's complete history
/// spans every warehouse that ever served them, readable even when the beneficiary is Inactive
/// (BR-INV-016). A Cancelled distribution is included, not hidden, matching the FR's own text.</summary>
#pragma warning disable AMS0002 // Org-wide by design (see the class doc comment) - a beneficiary's
// history is read by beneficiary id, never narrowed by the caller's own kept warehouses, the same
// shape as AccessRails' "does anyone still hold this" queries.
internal sealed class GetBeneficiaryDistributionHistoryHandler(InventoryDbContext db)
    : IQueryHandler<GetBeneficiaryDistributionHistoryQuery, IReadOnlyList<DistributionSummary>>
{
    public async Task<Result<IReadOnlyList<DistributionSummary>>> HandleAsync(GetBeneficiaryDistributionHistoryQuery query, CancellationToken ct = default)
    {
        List<DistributionSummary> summaries = await db.Distributions
            .Where(d => d.BeneficiaryId == query.BeneficiaryId && d.Status != DistributionStatus.Draft)
            .OrderByDescending(d => d.DistributionNumber).ThenBy(d => d.Id)
            .Select(d => new DistributionSummary(
                d.Id, d.DistributionNumber, d.BeneficiaryId, d.WarehouseId, d.DistributionDate,
                d.Status.ToString(), d.IssuedByEmployeeId, d.ProofFileId != null, d.Notes, d.Source.ToString(), d.SourceSupplierId))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<DistributionSummary>>(summaries);
    }
}
#pragma warning restore AMS0002
