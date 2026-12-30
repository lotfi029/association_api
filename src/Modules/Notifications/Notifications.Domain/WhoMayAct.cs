namespace Notifications.Domain;

/// <summary>Who may act on a record, and so who is told of it and may read it (<see cref="Receiver.MayActOn"/>). Each part that is set must
/// hold. It is one value: carried, stored and compared whole.</summary>
/// <param name="AnyOf">The holders of at least one of these permissions. Empty asks none; then <see cref="OnlyEmployeeId"/> is set.</param>
internal sealed record WhoMayAct(string[] AnyOf)
{
    /// <summary>The holders of every one of these permissions.</summary>
    public string[] AllOf { get; init; } = [];

    /// <summary>This employee alone.</summary>
    public Guid? OnlyEmployeeId { get; init; }

    /// <summary>Those who reach this fund.</summary>
    public Guid? FundId { get; init; }

    /// <summary>Those who reach every fund.</summary>
    public bool AllFunds { get; init; }

    /// <summary>Those whose departments hold this one.</summary>
    public Guid? DepartmentId { get; init; }

    /// <summary>The permissions by what they are; an array is compared by itself otherwise.</summary>
    public bool Equals(WhoMayAct? other) => other is not null
        && AnyOf.SequenceEqual(other.AnyOf) && AllOf.SequenceEqual(other.AllOf)
        && (OnlyEmployeeId, FundId, AllFunds, DepartmentId) == (other.OnlyEmployeeId, other.FundId, other.AllFunds, other.DepartmentId);

    public override int GetHashCode() => HashCode.Combine(AnyOf.Length, AllOf.Length, OnlyEmployeeId, FundId, AllFunds, DepartmentId);
}
