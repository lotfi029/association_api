namespace Notifications.Domain;

/// <summary>Where a record stands to its day, for a kind that is told more than once. It only moves on: a record that reaches a later
/// stage leaves the notification of the earlier one for a new one. The numbers are stored, and are those of <c>WaitingStage</c> in
/// the contracts.</summary>
internal enum Stage
{
    /// <summary>The kind is told once.</summary>
    None = 0,
    Before = 1,
    OnTheDay = 2,
    Late = 3,
}
