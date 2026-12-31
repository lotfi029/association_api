using System.ComponentModel.DataAnnotations;

namespace Notifications.Infrastructure;

internal sealed class NotificationOptions
{
    public const string SectionName = "Notifications";

    /// <summary>On in <c>appsettings.json</c>, for production too. Off: only «مدير النظام» has the bell and receives (association_docs#292, "Going live").</summary>
    public bool OpenForAll { get; init; }

    /// <summary>The least time between two checks, however many saves there are.</summary>
    [Range(1, 3600)]
    public int CheckGapSeconds { get; init; } = 60;

    /// <summary>The check runs this often with no save at all: a date passes, or a job saves by itself.</summary>
    [Range(1, 86400)]
    public int CheckEverySeconds { get; init; } = 900;

    /// <summary>The hour in Cairo from which the kinds that follow a date are told, once a day.</summary>
    [Range(0, 23)]
    public int MorningHour { get; init; } = 8;

    public bool IsOpenFor(Hr.Contracts.EmployeeAccess person) => OpenForAll || person.IsAdmin;
}
