using BuildingBlocks.Messaging;
using Hr.Contracts;
using Inventory.Contracts.Lookups;
using SharedKernel;

namespace Inventory.Application.Features.Lookups;

/// <summary>Inventory.Warehouses.AssignKeeper - the assign-keeper screen's own candidate picker,
/// backed by <see cref="IEmployeeDirectory.SearchAsync"/> (active employees only - a picker should
/// never offer a former employee as a new keeper).</summary>
internal sealed class GetWarehouseKeeperCandidatesHandler(IEmployeeDirectory employeeDirectory)
    : IQueryHandler<GetWarehouseKeeperCandidatesQuery, IReadOnlyList<EmployeeLookupItem>>
{
    public async Task<Result<IReadOnlyList<EmployeeLookupItem>>> HandleAsync(GetWarehouseKeeperCandidatesQuery query, CancellationToken ct = default)
    {
        int take = Math.Clamp(query.Take <= 0 ? 20 : query.Take, 1, 50);

        IReadOnlyList<EmployeeDirectoryRef> candidates = await employeeDirectory.SearchAsync(query.Search, take, activeOnly: true, ct);

        List<EmployeeLookupItem> items = [.. candidates.Select(e => new EmployeeLookupItem(e.Id, e.EmployeeNumber, e.FullNameAr, e.IsActive))];

        return Result.Success<IReadOnlyList<EmployeeLookupItem>>(items);
    }
}
