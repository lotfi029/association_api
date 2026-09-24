namespace Kitchen.Domain.Enums;

/// <summary>Plan §1 + D-KIT-20 (owner amendment): <see cref="Closed"/> is new - a request that
/// will never receive further issues (partial fulfilment accepted as final) leaves the open list
/// without pretending to be fully Issued.</summary>
internal enum MaterialRequestStatus : byte
{
    Draft = 1,
    Submitted = 2,
    PartiallyIssued = 3,
    Issued = 4,
    Rejected = 5,
    Cancelled = 6,
    Closed = 7,
}
