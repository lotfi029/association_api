using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class ContributionKindErrors
{
    public static readonly Error NotFound = Error.NotFound("ContributionKind.NotFound", "Contribution kind was not found.");

    /// <summary>RVF: every donation / purchase receipt needs an active kind that routes to inventory (D8).</summary>
    public static readonly Error LastRouting = Error.Conflict(
        "ContributionKind.LastRouting", "This is the last active kind that brings goods into inventory - receipts need it.");
}
