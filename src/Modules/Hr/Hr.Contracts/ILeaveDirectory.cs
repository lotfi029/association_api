namespace Hr.Contracts;

/// <summary>
/// KS-A1 (S10): who is on leave on a given date - for the kitchen staff dashboard (Kitchen reads it
/// through this contract only). It exposes nothing else about leave: no balances, reasons or history.
/// </summary>
public interface ILeaveDirectory
{
    /// <summary>The APPROVED vacations (annual or unpaid) of <paramref name="employeeIds"/> that cover
    /// <paramref name="date"/>. An hourly permission is a partial-day absence, not "on leave", and is
    /// not returned.</summary>
    Task<IReadOnlyList<OnLeaveRef>> GetOnLeaveAsync(IReadOnlyCollection<Guid> employeeIds, DateOnly date, CancellationToken ct = default);
}

public sealed record OnLeaveRef(Guid EmployeeId, string LeaveTypeNameAr, DateOnly From, DateOnly To);
