using System.Globalization;
using SharedKernel;

namespace Kitchen.Domain.Errors;

/// <summary>KX (FR-017, plan §3.9): extra material errors. Every code has an Arabic and an English resx entry; the
/// parameterized ones carry their values in <see cref="Error.Args"/> (a fixed {0} template, RV6).</summary>
internal static class ExtraErrors
{
    public static readonly Error NotFound = Error.NotFound("Extra.NotFound", "The extra material request was not found.");

    public static readonly Error OrderNotOpen = Error.Conflict(
        "Extra.OrderNotOpen", "Extras can be added only to an open production order.");

    public static readonly Error FractionNotAllowed = Error.Conflict(
        "Extra.FractionNotAllowed", "This material's unit does not allow fractions.");

    public static readonly Error ProductInactive = Error.Conflict(
        "Extra.ProductInactive", "This material is inactive and can't be requested.");

    public static readonly Error NotOpen = Error.Conflict(
        "Extra.NotOpen", "This extra is already rejected or cancelled.");

    /// <summary>Plan A1 (Q3): an extra is changed or removed only before its line produced it.</summary>
    public static readonly Error AlreadyProduced = Error.Conflict(
        "Extra.AlreadyProduced", "The line has already produced this extra; it can't be changed or removed.");

    public static readonly Error AlreadyInUse = Error.Conflict(
        "Extra.AlreadyInUse", "Part of this extra has already been issued, received or consumed; it can't be cancelled.");

}
