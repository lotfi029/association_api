using SharedKernel;

namespace Beneficiaries.Domain.Errors;

internal static class LookupErrors
{
    public static readonly Error SocialStatusNotFound = Error.NotFound("SocialStatus.NotFound", "Social status was not found.");
    public static readonly Error CaseTypeNotFound = Error.NotFound("CaseType.NotFound", "Case type was not found.");
}
