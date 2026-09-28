using Kitchen.Domain.Enums;
using SharedKernel;

namespace Kitchen.Domain.Production;

/// <summary>SE-A2 (F6): raised by every <see cref="ProductionOrder"/> status change; one handler writes the
/// <see cref="ProductionOrderStatusHistory"/> row in the same transaction. <see cref="BySystem"/> marks a
/// change the system made (readiness, top-up) - the row then carries no employee.</summary>
internal sealed record ProductionOrderStatusChanged(
    Guid OrderId, ProductionOrderStatus? FromStatus, ProductionOrderStatus ToStatus, bool BySystem, string? Note) : IDomainEvent;

/// <summary>
/// SE-A2 (F6): the insert-only timeline of an order's statuses (a trigger refuses UPDATE, DELETE and
/// TRUNCATE, like the ledgers). <see cref="FromStatus"/> is null for the creation row and for the
/// migration's synthetic row (<see cref="Note"/> = <c>migrated</c>). A null <see cref="EmployeeId"/> means the
/// system. Not an <see cref="Entity"/>: it has no active flag and is never updated.
/// </summary>
internal sealed class ProductionOrderStatusHistory
{
    private ProductionOrderStatusHistory()
    {
    }

    private ProductionOrderStatusHistory(
        Guid orderId, ProductionOrderStatus? fromStatus, ProductionOrderStatus toStatus, DateTime atUtc, Guid? employeeId, string? note)
    {
        Id = Guid.CreateVersion7();
        OrderId = orderId;
        FromStatus = fromStatus;
        ToStatus = toStatus;
        AtUtc = atUtc;
        EmployeeId = employeeId;
        Note = note;
    }

    public Guid Id { get; private set; }
    public Guid OrderId { get; private set; }
    public ProductionOrderStatus? FromStatus { get; private set; }
    public ProductionOrderStatus ToStatus { get; private set; }
    public DateTime AtUtc { get; private set; }
    public Guid? EmployeeId { get; private set; }
    public string? Note { get; private set; }

    public static ProductionOrderStatusHistory Record(
        Guid orderId, ProductionOrderStatus? fromStatus, ProductionOrderStatus toStatus, DateTime atUtc, Guid? employeeId, string? note) =>
        new(orderId, fromStatus, toStatus, atUtc, employeeId, note);
}
