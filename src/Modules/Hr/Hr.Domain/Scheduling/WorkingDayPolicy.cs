namespace Hr.Domain.Scheduling;

/// <summary>
/// Answers Q1 of the four blocking questions (CLAUDE.md's answered-questions table):
/// <c>LeaveBalanceCalculator</c> needs a working-day map, but <c>WorkingDayEvaluator</c> +
/// <c>hr.Holidays</c> + <c>hr.WorkSchedules</c> are all out of scope. This value object supplies
/// the same shape - a configurable weekend, defaulting to Friday+Saturday (Egypt), and no holiday
/// calendar. Known, accepted inaccuracy: a leave spanning Eid deducts balance for those days.
/// <para>
/// <c>public sealed class</c>, no I/O, no <c>DbContext</c> - the same shape every pure evaluator
/// in this module follows, and the reason it stays verifiable without a test suite.
/// </para>
/// </summary>
internal sealed class WorkingDayPolicy
{
    private readonly HashSet<DayOfWeek> _weekend;

    public WorkingDayPolicy(IEnumerable<DayOfWeek> weekend) => _weekend = [.. weekend];

    /// <summary>Friday + Saturday - the Egypt default (FR v2's own site is single-locale).</summary>
    public static WorkingDayPolicy Default { get; } = new([DayOfWeek.Friday, DayOfWeek.Saturday]);

    public WorkingDayResult Resolve(DateOnly date) =>
        _weekend.Contains(date.DayOfWeek) ? WorkingDayResult.Weekend() : WorkingDayResult.Working();

    /// <summary>Every date in <paramref name="startDate"/>..<paramref name="endDate"/> (inclusive),
    /// resolved - the shape <see cref="LeaveBalanceCalculator.CalculateTotalDays"/> requires: a
    /// map covering every date in the range, no exceptions, so a missing key can never be
    /// silently miscounted as non-working.</summary>
    public IReadOnlyDictionary<DateOnly, WorkingDayResult> ResolveRange(DateOnly startDate, DateOnly endDate)
    {
        var map = new Dictionary<DateOnly, WorkingDayResult>();
        for (DateOnly date = startDate; date <= endDate; date = date.AddDays(1))
        {
            map[date] = Resolve(date);
        }

        return map;
    }
}
