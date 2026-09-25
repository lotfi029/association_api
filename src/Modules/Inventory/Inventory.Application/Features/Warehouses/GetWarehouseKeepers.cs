using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Inventory.Contracts.Warehouses;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Warehouses;

internal sealed class GetWarehouseKeepersValidator : AbstractValidator<GetWarehouseKeepersQuery>
{
    public GetWarehouseKeepersValidator() => RuleFor(q => q.WarehouseId).NotEmpty();
}

/// <summary>Inventory.Warehouses.AssignKeeper - the assign-keeper screen's own read, gated
/// identically to the write side (matches the picker-gating precedent already used throughout
/// this port). B1 added <see cref="IEmployeeDirectory"/> to resolve keeper names - exactly ONE
/// batch <c>GetAsync</c> call per response (never N+1), joined back by a dictionary keyed on
/// <c>EmployeeId</c>; a stale/missing id falls back to <see cref="string.Empty"/> for both new
/// fields.</summary>
internal sealed class GetWarehouseKeepersHandler(InventoryDbContext db, IEmployeeDirectory employeeDirectory)
    : IQueryHandler<GetWarehouseKeepersQuery, IReadOnlyList<WarehouseKeeperItem>>
{
    public async Task<Result<IReadOnlyList<WarehouseKeeperItem>>> HandleAsync(GetWarehouseKeepersQuery query, CancellationToken ct = default)
    {
        List<(Guid EmployeeId, DateOnly AssignedOn)> keepers = await db.WarehouseKeepers
            .Where(k => k.WarehouseId == query.WarehouseId)
            .OrderBy(k => k.AssignedOn).ThenBy(k => k.EmployeeId)
            .Select(k => new ValueTuple<Guid, DateOnly>(k.EmployeeId, k.AssignedOn))
            .ToListAsync(ct);

        Guid[] employeeIds = [.. keepers.Select(k => k.EmployeeId).Distinct()];
        IReadOnlyList<EmployeeDirectoryRef> employees = await employeeDirectory.GetAsync(employeeIds, ct);
        var employeesById = employees.ToDictionary(e => e.Id);

        List<WarehouseKeeperItem> items = [.. keepers.Select(k =>
        {
            employeesById.TryGetValue(k.EmployeeId, out EmployeeDirectoryRef? employee);
            return new WarehouseKeeperItem(k.EmployeeId, k.AssignedOn, employee?.EmployeeNumber ?? string.Empty, employee?.FullNameAr ?? string.Empty);
        })];

        return Result.Success<IReadOnlyList<WarehouseKeeperItem>>(items);
    }
}
