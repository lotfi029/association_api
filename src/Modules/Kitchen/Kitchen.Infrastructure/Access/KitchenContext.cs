using BuildingBlocks;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Access;

/// <summary><see cref="IKitchenContext"/>'s implementation - mirrors
/// <c>Inventory.Infrastructure.Access.WarehouseContext</c>'s own shape exactly.</summary>
internal sealed class KitchenContext(KitchenDbContext db, ICurrentUser currentUser) : IKitchenContext
{
    private List<Guid>? _staffedKitchenIds;

    public IReadOnlyCollection<Guid> StaffedKitchenIds => _staffedKitchenIds ??= LoadStaffedKitchenIds();

    public bool HasAllKitchens => currentUser.HasPermission(KitchenPermissions.Kitchens.ViewAll);

    public bool CanOperateAllKitchens => currentUser.HasPermission(KitchenPermissions.Kitchens.OperateAll);

    private List<Guid> LoadStaffedKitchenIds()
    {
        if (!Guid.TryParse(currentUser.UserId, out Guid employeeId))
        {
            return [];
        }

        return db.KitchenStaff
            .Where(s => s.EmployeeId == employeeId)
            .Select(s => s.KitchenId)
            .ToList();
    }
}
