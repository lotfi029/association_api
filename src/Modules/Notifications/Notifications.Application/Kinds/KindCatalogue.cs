using Notifications.Domain;

namespace Notifications.Application.Kinds;

/// <summary>The text for a number of records (<see cref="BuildingBlocks.ArabicCount"/>), the stage they were told at, and the number of
/// days it was sent with (<see cref="DaysText"/>; 0 when none was).</summary>
internal delegate string TitleAr(int count, Stage stage, int days);

/// <summary>What the center knows of a kind: the module it is shown under, and its text.</summary>
internal sealed record KindDefinition(int Kind, string Module, TitleAr Title)
{
    /// <summary>A kind that is told once, and says no days.</summary>
    public KindDefinition(int kind, string module, Func<int, string> titleAr)
        : this(kind, module, (count, _, _) => titleAr(count))
    {
    }

    public string TitleAr(Notification notification, int count) => Title(count, notification.Stage, notification.Days ?? 0);

    /// <summary>Nothing waits in it: it says that something happened. It is deleted 90 days after it was sent, not after «تم».</summary>
    public bool OnlyInforms { get; init; }
}

/// <summary>The kinds of one module. A module of kinds is a class of its own beside the others: <see cref="KindCatalogue"/> finds it.</summary>
internal interface IKindDefinitions
{
    IEnumerable<KindDefinition> Kinds { get; }
}

/// <summary>The module names a row carries. The web shows a filter for each.</summary>
internal static class NotificationModules
{
    public const string Inventory = "inventory";
}

internal static class KindCatalogue
{
    private static readonly Dictionary<int, KindDefinition> ByKind = typeof(KindCatalogue).Assembly.GetTypes()
        .Where(t => t is { IsClass: true, IsAbstract: false } && t.IsAssignableTo(typeof(IKindDefinitions)))
        .SelectMany(t => ((IKindDefinitions)Activator.CreateInstance(t)!).Kinds)
        .ToDictionary(k => k.Kind);

    public static IReadOnlyCollection<KindDefinition> All => ByKind.Values;

    public static KindDefinition Of(int kind) => ByKind[kind];
}
