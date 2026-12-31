using System.Globalization;

namespace BuildingBlocks;

/// <summary>A count with its noun in the form Arabic asks for: «صنف»، «صنفان»، «5 أصناف»، «11 صنفًا»، «100 صنف». One and two are said by
/// the noun alone.</summary>
public static class ArabicCount
{
    /// <summary>«يوم واحد»، «يومين»، «7 أيام»، «30 يومًا»: after «خلال» or «منذ».</summary>
    public static string Days(int days) => days == 1 ? "يوم واحد" : Of(days, "يوم", "يومين", "أيام", "يومًا");

    /// <param name="count">At least 1.</param>
    /// <param name="one">«صنف»</param>
    /// <param name="two">«صنفان»</param>
    /// <param name="few">«أصناف», for 3 to 10.</param>
    /// <param name="many">«صنفًا», for 11 to 99.</param>
    public static string Of(int count, string one, string two, string few, string many) => count switch
    {
        1 => one,
        2 => two,
        _ => string.Create(CultureInfo.InvariantCulture, $"{count} {(count % 100) switch { >= 3 and <= 10 => few, >= 11 => many, _ => one }}"),
    };
}
