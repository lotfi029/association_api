namespace Hr.Domain.Enums;

/// <summary>Matches <c>hr."AspNetUsers".employment_status</c> - do not renumber, existing rows
/// depend on these values at cutover.</summary>
internal enum EmploymentStatus : byte
{
    Active = 1,
    Inactive = 2,
    Suspended = 3,
    Terminated = 4,
}
