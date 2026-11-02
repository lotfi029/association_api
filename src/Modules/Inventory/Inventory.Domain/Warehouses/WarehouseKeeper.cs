using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Warehouses;

/// <summary>
/// N2's warehouse-scope source table. Composite key <c>(WarehouseId, EmployeeId)</c> - no
/// surrogate Id, matching WBF's own shape exactly (confirmed by reading the source directly).
/// <see cref="EmployeeId"/> is a bare <c>Guid</c>, no navigation to Hr - FR-INT-INV-001, CLAUDE.md's
/// own no-FK-from-inv-to-hr rule.
/// </summary>
internal sealed class WarehouseKeeper : IAuditable
{
    private WarehouseKeeper()
    {
    }

    private WarehouseKeeper(Guid warehouseId, Guid employeeId, DateOnly assignedOn)
    {
        WarehouseId = warehouseId;
        EmployeeId = employeeId;
        AssignedOn = assignedOn;
    }

    public Guid WarehouseId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public DateOnly AssignedOn { get; private set; }

    public static Result<WarehouseKeeper> Create(Guid warehouseId, Guid employeeId, DateOnly assignedOn)
    {
        if (warehouseId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (employeeId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return new WarehouseKeeper(warehouseId, employeeId, assignedOn);
    }
}
