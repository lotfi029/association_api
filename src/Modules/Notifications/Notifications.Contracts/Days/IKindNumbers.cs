namespace Notifications.Contracts.Days;

/// <summary>The numbers of kinds that are settings of a module, by kind, as they are now: each person's list of kinds says them («قبل
/// الموعد بـ 7 أيام»), and few of those people may open the module's settings. A module implements it beside its waiting sources
/// (<see cref="Waiting.WaitingSourceRegistration.AddWaitingSources"/> finds it) and answers with the very setting its page and its
/// source read. It is changed in the module, never here.</summary>
public interface IKindNumbers
{
    Task<IReadOnlyDictionary<int, int>> GetAsync(CancellationToken ct = default);
}
