using SharedKernel;

namespace Kitchen.Domain.Kitchens;

/// <summary>Mirrors <c>Inventory.Domain.Warehouses.WarehouseKeeper</c>'s own composite-key shape
/// exactly - K2's own scope-source table. <see cref="EmployeeId"/> is a bare <c>Guid</c>, no
/// navigation to Hr (FR-INT-INV-001's own no-FK rule, mirrored here).</summary>
internal sealed class KitchenStaff : IAuditable
{
    private KitchenStaff()
    {
    }

    private KitchenStaff(Guid kitchenId, Guid employeeId, DateOnly assignedOn)
    {
        KitchenId = kitchenId;
        EmployeeId = employeeId;
        AssignedOn = assignedOn;
    }

    public Guid KitchenId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public DateOnly AssignedOn { get; private set; }

    public static KitchenStaff Create(Guid kitchenId, Guid employeeId, DateOnly assignedOn)
    {
        if (kitchenId == Guid.Empty)
        {
            throw new ArgumentException("Kitchen id is required.", nameof(kitchenId));
        }

        if (employeeId == Guid.Empty)
        {
            throw new ArgumentException("Employee id is required.", nameof(employeeId));
        }

        return new KitchenStaff(kitchenId, employeeId, assignedOn);
    }
}
