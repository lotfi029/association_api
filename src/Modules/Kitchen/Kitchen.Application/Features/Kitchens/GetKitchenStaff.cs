using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Kitchen.Contracts.Kitchens;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Kitchens;

internal sealed class GetKitchenStaffValidator : AbstractValidator<GetKitchenStaffQuery>
{
    public GetKitchenStaffValidator() => RuleFor(q => q.KitchenId).NotEmpty();
}

/// <summary>Kitchen.Kitchens.AssignStaff - the assign-staff screen's own read, gated identically
/// to the write side, matching Inventory's own GetWarehouseKeepersHandler precedent. B1 added
/// <see cref="IEmployeeDirectory"/> to resolve staff names - exactly ONE batch <c>GetAsync</c> call
/// per response (never N+1), joined back by a dictionary keyed on <c>EmployeeId</c>; a stale/
/// missing id falls back to <see cref="string.Empty"/> for both new fields.</summary>
internal sealed class GetKitchenStaffHandler(KitchenDbContext db, IEmployeeDirectory employeeDirectory)
    : IQueryHandler<GetKitchenStaffQuery, IReadOnlyList<KitchenStaffItem>>
{
    public async Task<Result<IReadOnlyList<KitchenStaffItem>>> HandleAsync(GetKitchenStaffQuery query, CancellationToken ct = default)
    {
        List<(Guid EmployeeId, DateOnly AssignedOn)> staff = await db.KitchenStaff
            .Where(s => s.KitchenId == query.KitchenId)
            .OrderBy(s => s.AssignedOn).ThenBy(s => s.EmployeeId)
            .Select(s => new ValueTuple<Guid, DateOnly>(s.EmployeeId, s.AssignedOn))
            .ToListAsync(ct);

        Guid[] employeeIds = [.. staff.Select(s => s.EmployeeId).Distinct()];
        IReadOnlyList<EmployeeDirectoryRef> employees = await employeeDirectory.GetAsync(employeeIds, ct);
        var employeesById = employees.ToDictionary(e => e.Id);

        List<KitchenStaffItem> items = [.. staff.Select(s =>
        {
            employeesById.TryGetValue(s.EmployeeId, out EmployeeDirectoryRef? employee);
            return new KitchenStaffItem(s.EmployeeId, s.AssignedOn, employee?.EmployeeNumber ?? string.Empty, employee?.FullNameAr ?? string.Empty);
        })];

        return Result.Success<IReadOnlyList<KitchenStaffItem>>(items);
    }
}
