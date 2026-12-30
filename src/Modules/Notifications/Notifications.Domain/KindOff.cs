namespace Notifications.Domain;

/// <summary>That a person turned a kind off for themselves. No row: it is on, as every kind is at first.</summary>
internal sealed class KindOff
{
    public Guid EmployeeId { get; private init; }
    public int Kind { get; private init; }
}
