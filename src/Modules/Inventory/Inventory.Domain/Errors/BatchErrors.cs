using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class BatchErrors
{
    public static readonly Error NotFound = Error.NotFound("Batch.NotFound", "Batch was not found.");
}
