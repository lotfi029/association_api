using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;

namespace Hr.Contracts.Preferences;

/// <summary>OP-71: the caller's own pins; a list with nothing saved is empty.</summary>
/// <param name="NotificationsBell">association_docs#293: the caller has the bell «الإشعارات». Read with the pins because the web reads
/// these once after every sign-in. Not a preference: only the GET fills it, and an older API leaves it out.</param>
/// <param name="PushKey">association_docs#306: the public key for web push. Left out while the server has none, or while the caller has no
/// bell: then the web shows nothing about push. Only the GET fills it.</param>
public sealed record MyPreferences(
    IReadOnlyList<string> MenuPins,
    IReadOnlyList<string> CreatePins,
    IReadOnlyList<string> ReportPins,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? NotificationsBell = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PushKey = null);

/// <summary>Always the caller's own: no employee id here, on the route or in the body.</summary>
public sealed record GetMyPreferencesQuery : IQuery<MyPreferences>;

/// <summary>Replaces one list (<c>menuPins</c>, <c>createPins</c> or <c>reportPins</c>) and answers all three. The ids arrive
/// unchecked, so a null list or a null id is refused, never a crash.</summary>
public sealed record ReplaceMyPreferenceCommand(string Key, IReadOnlyList<string?>? Ids) : ICommand<MyPreferences>;
