namespace Hr.Domain.Scheduling;

/// <summary>
/// Trimmed from Association's own record of the same name: no <c>WorkScheduleId</c>/
/// <c>Ambiguous</c> - both were work-schedule bookkeeping <see cref="WorkingDayPolicy"/> never
/// populates. A caller making an access decision must branch on <see cref="Reason"/>, never on
/// the bool alone - <see cref="LeaveBalanceCalculator"/> already does.
/// </summary>
internal sealed record WorkingDayResult(bool IsWorkingDay, WorkingDayReason Reason)
{
    public static WorkingDayResult Working() => new(true, WorkingDayReason.Working);

    public static WorkingDayResult Weekend() => new(false, WorkingDayReason.NotInMask);
}
