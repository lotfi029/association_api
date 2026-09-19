namespace Hr.Domain.Scheduling;

/// <summary>
/// Why a date is or is not a working day. Ported from Association's own type of the same name,
/// trimmed to the two reasons <see cref="WorkingDayPolicy"/> can actually produce
/// (<see cref="Working"/>, <see cref="NotInMask"/>) - <see cref="Holiday"/> and
/// <see cref="NoScheduleAssigned"/> stay declared, unreachable today, as the seam a future
/// attendance/holidays module fills in without changing <see cref="LeaveBalanceCalculator"/>'s
/// contract at all (see Q1 in CLAUDE.md's answered-questions table).
/// </summary>
internal enum WorkingDayReason
{
    Holiday,
    NotInMask,
    Working,
    NoScheduleAssigned,
}
