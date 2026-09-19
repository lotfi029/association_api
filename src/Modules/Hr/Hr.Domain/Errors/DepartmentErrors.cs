using SharedKernel;

namespace Hr.Domain.Errors;

internal static class DepartmentErrors
{
    public static readonly Error NotFound = Error.NotFound("Department.NotFound", "Department was not found.");

    public static readonly Error HasMembers = Error.Conflict(
        "Department.HasMembers", "This department still has employees assigned; move them before deleting it.");

    public static Error CodeTaken(string code) =>
        Error.Conflict("Department.CodeTaken", $"Department code '{code}' is already in use.");
}
