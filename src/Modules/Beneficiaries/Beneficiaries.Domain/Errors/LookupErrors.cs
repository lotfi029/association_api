using SharedKernel;

namespace Beneficiaries.Domain.Errors;

internal static class LookupErrors
{
    public static readonly Error SocialStatusNotFound = Error.NotFound("SocialStatus.NotFound", "Social status was not found.");
    public static readonly Error CaseTypeNotFound = Error.NotFound("CaseType.NotFound", "Case type was not found.");

    // BS-A2: the priority list.
    public static readonly Error PriorityNotFound = Error.NotFound("Priority.NotFound", "Priority was not found.");
    public static readonly Error PriorityRankTaken = Error.Conflict("Priority.RankTaken", "Another priority already has this rank.");
}
