using SharedKernel;

namespace Kitchen.Domain.Errors;

/// <summary>KFIX-1/F2. Read-side only - <c>MealBatch</c> has no CRUD of its own, only the
/// by-id/list reads this session adds.</summary>
internal static class MealBatchErrors
{
    public static readonly Error NotFound = Error.NotFound("MealBatch.NotFound", "Meal batch was not found.");
}
