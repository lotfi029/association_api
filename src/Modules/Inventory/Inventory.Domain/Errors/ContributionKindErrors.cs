using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class ContributionKindErrors
{
    public static readonly Error NotFound = Error.NotFound("ContributionKind.NotFound", "Contribution kind was not found.");
}
