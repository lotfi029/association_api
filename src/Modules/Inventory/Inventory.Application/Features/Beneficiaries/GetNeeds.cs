using BuildingBlocks.Messaging;
using Inventory.Contracts.Beneficiaries;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Beneficiaries;

internal sealed class GetNeedsByBeneficiaryHandler(InventoryDbContext db)
    : IQueryHandler<GetNeedsByBeneficiaryQuery, IReadOnlyList<NeedSummary>>
{
    public async Task<Result<IReadOnlyList<NeedSummary>>> HandleAsync(GetNeedsByBeneficiaryQuery query, CancellationToken ct = default)
    {
        List<NeedSummary> summaries = await db.BeneficiaryNeeds
            .Where(n => n.BeneficiaryId == query.BeneficiaryId)
            .OrderBy(n => n.StartDate).ThenBy(n => n.Id)
            .Select(n => new NeedSummary(
                n.Id, n.BeneficiaryId, n.ProductId, n.RequiredQuantity, n.Frequency.ToString(),
                n.StartDate, n.EndDate, n.Status.ToString(), n.Notes))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<NeedSummary>>(summaries);
    }
}

internal sealed class GetNeedHandler(InventoryDbContext db) : IQueryHandler<GetNeedQuery, NeedSummary>
{
    public async Task<Result<NeedSummary>> HandleAsync(GetNeedQuery query, CancellationToken ct = default)
    {
        NeedSummary? summary = await db.BeneficiaryNeeds
            .Where(n => n.Id == query.Id)
            .Select(n => new NeedSummary(
                n.Id, n.BeneficiaryId, n.ProductId, n.RequiredQuantity, n.Frequency.ToString(),
                n.StartDate, n.EndDate, n.Status.ToString(), n.Notes))
            .FirstOrDefaultAsync(ct);

        return summary is null ? Result.Failure<NeedSummary>(NeedErrors.NotFound) : Result.Success(summary);
    }
}
