namespace Finance.Domain.Enums;

internal enum ReconciliationStatus : byte
{
    Draft = 1,
    PendingApproval = 2,
    Approved = 3,
    Cancelled = 4,
}
