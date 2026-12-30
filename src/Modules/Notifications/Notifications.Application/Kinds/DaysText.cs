using BuildingBlocks;

namespace Notifications.Application.Kinds;

/// <summary>The number of days of a setting, as a text says it.</summary>
internal static class DaysText
{
    /// <summary>«خلال 7 أيام»; «اليوم» when the setting is 0.</summary>
    public static string Within(int days) => days == 0 ? "اليوم" : $"خلال {ArabicCount.Days(days)}";
}
