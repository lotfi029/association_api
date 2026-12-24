using SharedKernel;

namespace Hr.Domain.Errors;

/// <summary>OP-71: the refusals of an employee's own preferences. Coded errors rather than validator messages, because a
/// validator message is Arabic only and these need both languages.</summary>
internal static class PreferenceErrors
{
    public static readonly Error UnknownKey = Error.BadRequest(
        "Preference.UnknownKey", "This preference is not known. Use menuPins, createPins or reportPins.");

    public static readonly Error TooManyIds = Error.BadRequest(
        "Preference.TooManyIds", "A list can hold at most 50 pinned items.");

    public static readonly Error InvalidId = Error.BadRequest(
        "Preference.InvalidId", "A pinned item's id must be 1 to 64 characters.");
}
