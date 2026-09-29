namespace Finance.Domain.Enums;

/// <summary>D-FIN-11: only <see cref="Approved"/> moves money.</summary>
internal enum TransactionStatus : byte
{
    Draft = 1,
    PendingApproval = 2,
    Approved = 3,
    Rejected = 4,
    Cancelled = 5,
}
