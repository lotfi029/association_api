using System.Globalization;
using BuildingBlocks;

namespace BuildingBlocks.Documents;

/// <summary>FC A4: the export's number, money and date forms. Latin digits (the house rule); money «1,500 ج.م» / «-500 ج.م»;
/// dates dd/MM/yyyy; instants dd/MM/yyyy HH:mm in Africa/Cairo.</summary>
public static class ArabicFormat
{
    public const string Dash = "—";

    /// <summary>«1,500 ج.م» / «-500 ج.م»: left-to-right marks around the signed number keep the minus in front of it.</summary>
    public static string Money(decimal? amount) => amount is decimal a
        ? $"\u200E{(a < 0 ? "-" : "")}{Math.Abs(a).ToString(Math.Abs(a) % 1 == 0 ? "#,0" : "#,0.00", CultureInfo.InvariantCulture)}\u200E ج.م"
        : Dash;

    public static string Number(decimal? value) => value is decimal v
        ? v.ToString(v % 1 == 0 ? "#,0" : "#,0.##", CultureInfo.InvariantCulture)
        : Dash;

    public static string Date(DateOnly? date) => date?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? Dash;

    public static string Instant(DateTime? utc) => utc is DateTime d
        ? Ltr(OrganizationCalendar.ToLocalTime(new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc))).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture))
        : Dash;

    /// <summary>A left-to-right isolate (U+2066 … U+2069): keeps «01/11/2026 11:20» in its own order inside Arabic text.</summary>
    public static string Ltr(string text) => $"\u2066{text}\u2069";

    public static string Age(int? years) => years is int y ? $"{y} سنة" : Dash;

    public static string Text(string? value) => string.IsNullOrWhiteSpace(value) ? Dash : value.Trim();

    public static string YesNo(bool? value, string yes = "نعم", string no = "لا") => value is bool b ? (b ? yes : no) : Dash;
}
