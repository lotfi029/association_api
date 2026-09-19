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

    /// <summary>H14: ported from the source's real `LeaveTypeService.CheckNameTakenAsync` - checked
    /// by the caller (a query, which `LeaveType`'s own pure domain type cannot make - its class doc
    /// comment says so explicitly, H1), against `NameAr` only, no DB unique index either side (matches
    /// the source: a query-time check, not a constraint).</summary>
    public static readonly Error NameTaken =
        Error.Conflict("LeaveType.NameTaken", "A leave type with this Arabic name already exists.");
}
