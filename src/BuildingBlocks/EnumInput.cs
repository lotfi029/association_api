namespace BuildingBlocks;

/// <summary>
/// INV-FIX-4/M4. A caller-supplied enum string (a report filter, a command's own reason/status
/// field) deserves the same two checks every time: does it parse at all, and does the parsed value
/// actually name a real member - <c>Enum.TryParse</c> alone accepts an underlying numeric string
/// (e.g. <c>"99"</c>) as "successfully parsed" even when no member has that value, silently
/// producing a garbage enum instance rather than a validation failure.
/// </summary>
public static class EnumInput
{
    public static bool TryParseDefined<T>(string? value, out T result) where T : struct, Enum
    {
        if (value is not null && Enum.TryParse(value, ignoreCase: true, out result) && Enum.IsDefined(result))
        {
            return true;
        }

        result = default;
        return false;
    }
}
