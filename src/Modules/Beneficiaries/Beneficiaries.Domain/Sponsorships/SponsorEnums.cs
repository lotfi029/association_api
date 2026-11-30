namespace Beneficiaries.Domain.Sponsorships;

/// <summary>SPN: the unit a duration type counts in.</summary>
internal enum DurationUnit : byte
{
    Day = 1,
    Week = 2,
    Month = 3,
    Year = 4,
}

internal enum SponsorNeedKind : byte
{
    OneTime = 1,
    Repeating = 2,
}

internal enum SponsorNeedNature : byte
{
    Cash = 1,
    Goods = 2,
}

/// <summary>Draft → PendingApproval → Approved → Sponsored (a live assignment) → Ended / Cancelled.</summary>
internal enum SponsorNeedStatus : byte
{
    Draft = 1,
    PendingApproval = 2,
    Approved = 3,
    Sponsored = 4,
    Ended = 5,
    Cancelled = 6,
}

/// <summary>A cost row is the need's cost, or (goods only) the cash a sponsor pays instead.</summary>
internal enum NeedCostKind : byte
{
    Cost = 1,
    CashAlternative = 2,
}

internal enum PriceSource : byte
{
    Manual = 1,
    Inventory = 2,
}

internal enum ChangeStatus : byte
{
    Proposed = 1,
    Approved = 2,
    Rejected = 3,
}

internal enum SponsorshipType : byte
{
    Direct = 1,
    Batch = 2,
}

internal enum SponsorshipStatus : byte
{
    Draft = 1,
    Active = 2,
    Suspended = 3,
    Closed = 4,
}

/// <summary>Full = the direct sponsor (the whole cost); Fixed = a fixed amount every period into the batch pool;
/// Responsible = the actual cost of the needs assigned to him.</summary>
internal enum MemberShare : byte
{
    Full = 1,
    Fixed = 2,
    Responsible = 3,
}

internal enum PaysIn : byte
{
    Cash = 1,
    Goods = 2,
}

internal enum MemberStatus : byte
{
    Active = 1,
    Ended = 2,
}

internal enum AssignmentSource : byte
{
    File = 1,
    Engine = 2,
}

internal enum AssignmentStatus : byte
{
    Active = 1,
    Ended = 2,
}

internal enum DueStatus : byte
{
    Ordered = 1,
    Released = 2,
}

internal enum SponsorPaymentStatus : byte
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
    Cancelled = 4,
}

internal enum OrderKind : byte
{
    Cash = 1,
    Goods = 2,
}

/// <summary>Prepared → Approved (another person) → Executed → Completed; Cancelled while Prepared or Approved.</summary>
internal enum OrderStatus : byte
{
    Prepared = 1,
    Approved = 2,
    Executed = 3,
    Completed = 4,
    Cancelled = 5,
}

/// <summary>Who pays the line: the responsible / direct sponsor, the batch pool, or the pool as an advance on a late sponsor.</summary>
internal enum FundedBy : byte
{
    Member = 1,
    Pool = 2,
    Advance = 3,
}

internal enum DeliveryStatus : byte
{
    Pending = 1,
    Delivered = 2,
    NotReceived = 3,
}

/// <summary>What a <see cref="SpnEvent"/> row is about.</summary>
internal enum SpnSubject : byte
{
    Need = 1,
    Sponsorship = 2,
    Assignment = 3,
    Payment = 4,
    Order = 5,
}
