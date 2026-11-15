using SharedKernel;

namespace Kitchen.Domain.Deletion;

/// <summary>KV2 (BRD G-2, §19.1 step 4, R4): one row per delete - entity, number, reason, who, when, the JSON snapshot of every
/// deleted row (the record and its cascade) and the numbers of the cancelled Inventory documents. Insert-only; never deleted.</summary>
internal sealed class DeletionLog
{
    private DeletionLog()
    {
    }

    public Guid Id { get; private set; }
    public Guid KitchenId { get; private set; }
    public Guid? SeasonId { get; private set; }
    public string Entity { get; private set; } = null!;
    public Guid EntityId { get; private set; }
    public string? Number { get; private set; }
    public string Reason { get; private set; } = null!;
    public string SnapshotJson { get; private set; } = null!;
    public string? CancelledInvDocs { get; private set; }
    public int RowCount { get; private set; }
    public Guid? EmployeeId { get; private set; }
    public DateTime AtUtc { get; private set; }

    public static Result<DeletionLog> Record(
        Guid kitchenId, Guid? seasonId, string entity, Guid entityId, string? number, string reason, string snapshotJson, string? cancelledInvDocs,
        int rowCount, Guid? employeeId, DateTime atUtc)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return Errors.DeleteErrors.ReasonRequired;
        }

        return new DeletionLog
        {
            Id = Guid.CreateVersion7(),
            KitchenId = kitchenId,
            SeasonId = seasonId,
            Entity = entity,
            EntityId = entityId,
            Number = number,
            Reason = reason.Trim(),
            SnapshotJson = snapshotJson,
            CancelledInvDocs = cancelledInvDocs,
            RowCount = rowCount,
            EmployeeId = employeeId,
            AtUtc = atUtc,
        };
    }
}
