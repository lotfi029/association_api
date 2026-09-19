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
}
