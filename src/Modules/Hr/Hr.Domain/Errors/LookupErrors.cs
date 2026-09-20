using SharedKernel;

namespace Hr.Domain.Errors;

/// <summary>Shared across the lookup-shaped entities: <see cref="JobTitle"/>,
/// <see cref="ContractType"/>. LEAVE-2 removed <c>LeaveType</c> and its three error codes
/// (<c>NameRequired</c>/<c>BalanceNegative</c>/<c>NameTaken</c>) along with the entity - the
/// rebuilt leave domain has no admin-configurable leave-type lookup anymore.</summary>
internal static class LookupErrors
{
    public static readonly Error JobTitleNotFound = Error.NotFound("JobTitle.NotFound", "Job title was not found.");

    public static readonly Error ContractTypeNotFound =
        Error.NotFound("ContractType.NotFound", "Contract type was not found.");
}
