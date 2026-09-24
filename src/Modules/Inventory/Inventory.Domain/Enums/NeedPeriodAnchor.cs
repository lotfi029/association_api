namespace Inventory.Domain.Enums;

/// <summary>Governed by the setting <c>Inventory.NeedPeriodAnchor</c> (default
/// <see cref="Calendar"/>). Changing it affects future evaluation only and never rewrites
/// history - the setting is read at the call site and passed into the need-due evaluator as a
/// parameter, never read by the evaluator itself (N5).</summary>
internal enum NeedPeriodAnchor : byte
{
    /// <summary>The period is anchored on the calendar, not on the last distribution date: a
    /// Monthly need starting 2026-03-14 is due once in each calendar month from March onward.</summary>
    Calendar = 1,

    /// <summary>The period anchors on the last confirmed distribution - the next period starts
    /// the day after it (or on the Need's start date, if there is no confirmed distribution
    /// yet).</summary>
    Rolling = 2,
}
