using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class KitchenErrors
{
    public static readonly Error NotFound = Error.NotFound("Kitchen.NotFound", "Kitchen was not found.");

    public static readonly Error StaffAlreadyAssigned =
        Error.Conflict("Kitchen.StaffAlreadyAssigned", "This employee is already staff of this kitchen.");

    public static readonly Error StaffNotAssigned =
        Error.NotFound("Kitchen.StaffNotAssigned", "This employee is not staff of this kitchen.");
}
