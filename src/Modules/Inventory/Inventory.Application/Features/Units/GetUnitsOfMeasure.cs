using BuildingBlocks.Messaging;
using Inventory.Contracts.Units;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Units;

internal sealed class GetUnitsOfMeasureHandler(InventoryDbContext db)
    : IQueryHandler<GetUnitsOfMeasureQuery, IReadOnlyList<UnitOfMeasureSummary>>
{
    public async Task<Result<IReadOnlyList<UnitOfMeasureSummary>>> HandleAsync(GetUnitsOfMeasureQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Lookups.UnitOfMeasure> units = db.UnitsOfMeasure;
        if (!query.IncludeInactive)
        {
            units = units.Where(u => u.IsActive);
        }

        List<UnitOfMeasureSummary> summaries = await units
            .OrderBy(u => u.SortOrder).ThenBy(u => u.NameAr).ThenBy(u => u.Id)
            .Select(u => new UnitOfMeasureSummary(u.Id, u.NameAr, u.Symbol, u.AllowsFractions, u.IsActive, u.Code, u.SortOrder))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<UnitOfMeasureSummary>>(summaries);
    }
}
