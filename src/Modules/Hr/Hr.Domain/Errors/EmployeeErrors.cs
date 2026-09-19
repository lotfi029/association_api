using SharedKernel;

namespace Hr.Domain.Errors;

internal static class EmployeeErrors
{
    public static readonly Error NotFound = Error.NotFound("Employee.NotFound", "Employee was not found.");

    /// <summary>FR-EMP-006: Terminated is final - no transition out of it, including to itself,
    /// is a no-op.</summary>
    public static readonly Error AlreadyTerminated =
        Error.Conflict("Employee.AlreadyTerminated", "This employee is Terminated; no further status transition is permitted.");

    public static Error IllegalStatusTransition(Enums.EmploymentStatus from, Enums.EmploymentStatus to) =>
        Error.Conflict("Employee.IllegalStatusTransition", $"{from} -> {to} is not a legal transition.");

    public static readonly Error TerminationDateRequired = Error.BadRequest(
        "Employee.TerminationDateRequired", "A termination date is required when status becomes Terminated.");

    public static readonly Error NationalIdInvalidFormat = Error.BadRequest(
        "Employee.NationalIdInvalidFormat", "National ID is not a structurally valid 14-digit Egyptian national ID.");

    public static readonly Error NationalIdTaken =
        Error.Conflict("Employee.NationalIdTaken", "This national ID is already in use by another employee.");

    public static readonly Error EmployeeNumberTaken =
        Error.Conflict("Employee.EmployeeNumberTaken", "This employee number is already in use.");

    public static readonly Error UserNameGenerationFailed = Error.Conflict(
        "Employee.UserNameGenerationFailed", "Could not generate a unique username after several attempts.");

    public static readonly Error LastAssignPermissionsHolder = Error.Forbidden(
        "Employee.LastAssignPermissionsHolder",
        "This would leave no enabled employee holding Identity.Roles.AssignPermissions.");

    public static readonly Error EmailRequiredForAccess = Error.BadRequest(
        "Employee.EmailRequiredForAccess", "An email address is required before granting system access.");

    public static Error PasswordSetFailed(string description) =>
        Error.FromException("Employee.PasswordSetFailed", description);
}
