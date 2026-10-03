using SharedKernel;

namespace Hr.Domain.Errors;

internal static class DepartmentErrors
{
    public static readonly Error NotFound = Error.NotFound("Department.NotFound", "Department was not found.");

    /// <summary>RV6 (HR-M6): an inactive department can't be newly chosen for an employee.</summary>
    public static readonly Error Inactive = Error.Conflict("Department.Inactive", "This department is inactive.");

    /// <summary>RV6 (HR-L3): a department manager must be an Active employee.</summary>
    public static readonly Error ManagerNotActive = Error.Conflict("Department.ManagerNotActive", "The chosen manager is not an active employee.");

    public static readonly Error HasMembers = Error.Conflict(
        "Department.HasMembers", "This department still has employees assigned; move them before deleting it.");

    public static Error CodeTaken(string code) =>
        Error.Conflict("Department.CodeTaken", $"Department code '{code}' is already in use.");
}
