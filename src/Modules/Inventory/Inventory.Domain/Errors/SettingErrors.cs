using SharedKernel;

namespace Inventory.Domain.Errors;

internal static class SettingErrors
{
    public static readonly Error NotFound = Error.NotFound("Setting.NotFound", "Setting was not found.");
    public static readonly Error InvalidValue = Error.BadRequest("Setting.InvalidValue", "This value is not valid for the given setting.");
}
