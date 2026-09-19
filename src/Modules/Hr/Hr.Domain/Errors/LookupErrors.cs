using SharedKernel;

namespace Hr.Domain.Errors;

/// <summary>Shared across the lookup-shaped entities: <see cref="JobTitle"/>,
/// <see cref="ContractType"/>, <see cref="LeaveType"/>.</summary>
internal static class LookupErrors
{
    public static readonly Error JobTitleNotFound = Error.NotFound("JobTitle.NotFound", "Job title was not found.");

    public static readonly Error ContractTypeNotFound =
        Error.NotFound("ContractType.NotFound", "Contract type was not found.");

    public static readonly Error LeaveTypeNotFound = Error.NotFound("LeaveType.NotFound", "Leave type was not found.");

    public static readonly Error NameRequired =
        Error.BadRequest("LeaveType.NameRequired", "The Arabic name is required.");

    public static readonly Error BalanceNegative =
        Error.BadRequest("LeaveType.BalanceNegative", "Annual balance days cannot be negative.");
}
