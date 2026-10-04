namespace Finance.Domain.Enums;

/// <summary>Rev. 2 §3.1: the stored lifecycle of a loan. The sheet statuses (متأخر, منتظم …) are computed on read by <c>LoanMath</c>.</summary>
internal enum LoanStatus : byte
{
    Draft = 1,
    AwaitingApproval = 2,
    PayoutPending = 3,
    Active = 4,
    Paid = 5,
    WrittenOff = 6,
    Cancelled = 7,
}
