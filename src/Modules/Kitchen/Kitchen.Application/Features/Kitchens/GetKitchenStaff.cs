using BuildingBlocks.Messaging;
using FluentValidation;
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
/// to the write side, matching Inventory's own GetWarehouseKeepersHandler precedent.</summary>
internal sealed class GetKitchenStaffHandler(KitchenDbContext db)
    : IQueryHandler<GetKitchenStaffQuery, IReadOnlyList<KitchenStaffItem>>
{
    public async Task<Result<IReadOnlyList<KitchenStaffItem>>> HandleAsync(GetKitchenStaffQuery query, CancellationToken ct = default)
    {
        List<KitchenStaffItem> staff = await db.KitchenStaff
            .Where(s => s.KitchenId == query.KitchenId)
            .OrderBy(s => s.AssignedOn).ThenBy(s => s.EmployeeId)
            .Select(s => new KitchenStaffItem(s.EmployeeId, s.AssignedOn))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<KitchenStaffItem>>(staff);
    }
}
