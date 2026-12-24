using BuildingBlocks.Messaging;

namespace Hr.Contracts.Preferences;

/// <summary>OP-71: the caller's own pins; a list with nothing saved is empty.</summary>
public sealed record MyPreferences(
    IReadOnlyList<string> MenuPins,
    IReadOnlyList<string> CreatePins,
    IReadOnlyList<string> ReportPins);

/// <summary>Always the caller's own: no employee id here, on the route or in the body.</summary>
public sealed record GetMyPreferencesQuery : IQuery<MyPreferences>;

/// <summary>Replaces one list (<c>menuPins</c>, <c>createPins</c> or <c>reportPins</c>) and answers all three. The ids arrive
/// unchecked, so a null list or a null id is refused, never a crash.</summary>
public sealed record ReplaceMyPreferenceCommand(string Key, IReadOnlyList<string?>? Ids) : ICommand<MyPreferences>;
