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

    /// <summary>A kind that says one of several things of one record, each with its own words (<c>WaitingRecord.Text</c>). It is
    /// <see cref="OneEach"/>: its words have no form for two.</summary>
    public KindDefinition(int kind, string module, IReadOnlyList<string> texts)
        : this(kind, module, _ => texts[0])
    {
        Texts = texts;
        OneEach = true;
    }

    public IReadOnlyList<string> Texts { get; } = [];

    public string TitleAr(Notification notification, int count) =>
        Texts.ElementAtOrDefault(notification.Text) ?? Title(count, notification.Stage, notification.Days ?? 0);

    /// <summary>What a push says in place of the title, when that would tell a stranger too much on a locked screen (association_docs#306). It is
    /// the same for any number of records.</summary>
    public string? OnLockedScreen { get; init; }

    /// <summary>Nothing waits in it: it says that something happened. It has no «تم», is unread until it is opened, and is deleted 90 days
    /// after it was sent.</summary>
    public bool OnlyInforms { get; init; }

    /// <summary>Never told together with others of its kind: two records in one check are two notifications.</summary>
    public bool OneEach { get; init; }

    /// <summary>A record that waits again is told again, also within 24 hours of «تم»: each time is an event of its own (association_docs#313).</summary>
    public bool AlwaysNew { get; init; }

    /// <summary>Who can receive the kind at all, for the list of a person's own kinds (association_docs#296): the holders of at least one of
    /// these permissions, by their names in the catalog. Empty: no permission is asked, it reaches the person it is about (16, 38, 39, 40).
    /// The records say who is told; the check says so in the log when the two do not agree (<see cref="Agrees"/>).</summary>
    public IReadOnlyList<string> ReceivedBy { get; init; } = [];

    /// <summary>Permissions the person must hold as well, every one of them (kind 8).</summary>
    public IReadOnlyList<string> AlsoNeeds { get; init; } = [];

    /// <summary>Its records do not all ask for the same: a record of 7 or 12 asks for one of <see cref="ReceivedBy"/>, and a draft (39) for
    /// what its own page asks.</summary>
    public bool RecordsDiffer { get; init; }

    public bool CanBeReceivedWith(IReadOnlySet<string> held) =>
        (ReceivedBy.Count == 0 || ReceivedBy.Any(held.Contains)) && AlsoNeeds.All(held.Contains);

    /// <summary>A record of the kind asks for what <see cref="ReceivedBy"/> and <see cref="AlsoNeeds"/> say, so nobody is offered a kind that
    /// can't reach them, and nobody is told of one that their list does not show. A record may ask for the health permission as well.</summary>
    public bool Agrees(WhoMayAct who)
    {
        bool anyOf = RecordsDiffer
            ? ReceivedBy.Count == 0 || who.AnyOf.Length > 0 && who.AnyOf.All(ReceivedBy.Contains)
            : who.AnyOf.Order().SequenceEqual(ReceivedBy.Order());
        IEnumerable<string> asked = who.AllFunds ? [.. who.AllOf, AllFunds] : who.AllOf;
        return anyOf && (RecordsDiffer && ReceivedBy.Count == 0 || asked.Where(p => p != Health).Order().SequenceEqual(AlsoNeeds.Order()));
    }

    private const string AllFunds = "Finance.Funds.AllFunds";
    private const string Health = "Inventory.Beneficiaries.Members.Health";
}

/// <summary>The kinds of one module. A module of kinds is a class of its own beside the others: <see cref="KindCatalogue"/> finds it.</summary>
internal interface IKindDefinitions
{
    IEnumerable<KindDefinition> Kinds { get; }
}

/// <summary>The module names a row carries. The web shows a filter for each.</summary>
internal static class NotificationModules
{
    public const string Sponsorships = "sponsorships";
    public const string Families = "families";
    public const string Inventory = "inventory";
    public const string Kitchen = "kitchen";
    public const string Finance = "finance";
    public const string Employees = "employees";

    /// <summary>What is about the person alone: their password, their exception, their drafts.</summary>
    public const string Me = "me";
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
