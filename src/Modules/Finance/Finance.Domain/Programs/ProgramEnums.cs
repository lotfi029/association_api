namespace Finance.Domain.Programs;

/// <summary>SE-1 (sponsor engine): a program's life. Draft → Planned → Active → Closed; Closed is final.</summary>
internal enum ProgramStatus : byte
{
    Draft = 1,
    Planned = 2,
    Active = 3,
    Closed = 4,
}

/// <summary>SE-1: how a sponsor commits to a program. Fixed = a fixed monthly amount into the pool (or earmarked);
/// PerBeneficiary = the monthly amount is per enrolled beneficiary he shares (the shares decide who).</summary>
internal enum CommitmentKind : byte
{
    Fixed = 1,
    PerBeneficiary = 2,
}

/// <summary>SE-1: a sponsor's commitment status.</summary>
internal enum CommitmentStatus : byte
{
    Active = 1,
    Paused = 2,
    Ended = 3,
}

/// <summary>SE-1: an enrollment (a family, or one person of it, in a program).</summary>
internal enum EnrollmentStatus : byte
{
    Waiting = 1,
    Active = 2,
    Paused = 3,
    Exited = 4,
}

/// <summary>SE-1 (owner answer 2): what happens to the sponsor's earmarked balance when a beneficiary exits.</summary>
internal enum ExitSettlement : byte
{
    /// <summary>The earmarked balance goes to the program's pool.</summary>
    ToPool = 1,

    /// <summary>The sponsor's required amount is reduced instead.</summary>
    ReduceSponsor = 2,
}

/// <summary>SE-1: the program history kinds (insert-only <c>ProgramEvents</c>).</summary>
internal enum ProgramEventKind : byte
{
    Created = 1,
    StatusChanged = 2,
    Updated = 3,
    ItemAdded = 4,
    ItemRemoved = 5,
    SponsorAdded = 6,
    SponsorAmended = 7,
    SponsorPaused = 8,
    SponsorResumed = 9,
    SponsorEnded = 10,
    Enrolled = 11,
    Waitlisted = 12,
    EnrollmentActivated = 13,
    EnrollmentPaused = 14,
    EnrollmentResumed = 15,
    SharesChanged = 16,
    Exited = 17,
    Migrated = 18,
}
