using BuildingBlocks;

namespace Notifications.Application.Kinds;

/// <summary>The number of days of a setting, as a text says it.</summary>
internal static class DaysText
{
    /// <summary>«يوم واحد»، «يومين»، «7 أيام»، «30 يومًا»: after «خلال» or «منذ».</summary>
    public static string Of(int days) => days == 1 ? "يوم واحد" : ArabicCount.Of(days, "يوم", "يومين", "أيام", "يومًا");

    /// <summary>«خلال 7 أيام»; «اليوم» when the setting is 0.</summary>
    public static string Within(int days) => days == 0 ? "اليوم" : $"خلال {Of(days)}";
}
