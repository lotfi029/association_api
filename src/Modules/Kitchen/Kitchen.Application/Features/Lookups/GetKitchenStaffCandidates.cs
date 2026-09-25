using BuildingBlocks.Messaging;
using Hr.Contracts;
using Kitchen.Contracts.Lookups;
using SharedKernel;

namespace Kitchen.Application.Features.Lookups;

/// <summary>Kitchen.Kitchens.AssignStaff - the assign-staff screen's own candidate picker, backed
/// by <see cref="IEmployeeDirectory.SearchAsync"/> (active employees only - a picker should never
/// offer a former employee as a new staff assignment). Mirrors Inventory's own
/// GetWarehouseKeeperCandidatesHandler exactly.</summary>
internal sealed class GetKitchenStaffCandidatesHandler(IEmployeeDirectory employeeDirectory)
    : IQueryHandler<GetKitchenStaffCandidatesQuery, IReadOnlyList<EmployeeLookupItem>>
{
    public async Task<Result<IReadOnlyList<EmployeeLookupItem>>> HandleAsync(GetKitchenStaffCandidatesQuery query, CancellationToken ct = default)
    {
        int take = Math.Clamp(query.Take <= 0 ? 20 : query.Take, 1, 50);

        IReadOnlyList<EmployeeDirectoryRef> candidates = await employeeDirectory.SearchAsync(query.Search, take, activeOnly: true, ct);

        List<EmployeeLookupItem> items = [.. candidates.Select(e => new EmployeeLookupItem(e.Id, e.EmployeeNumber, e.FullNameAr, e.IsActive))];

        return Result.Success<IReadOnlyList<EmployeeLookupItem>>(items);
    }
}
