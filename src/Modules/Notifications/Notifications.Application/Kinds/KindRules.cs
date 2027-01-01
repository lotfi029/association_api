using Notifications.Domain;
using Notifications.Infrastructure.Check;

namespace Notifications.Application.Kinds;

internal sealed class KindRules : IKindRules
{
    public int[] OnlyInform { get; } = [.. KindCatalogue.All.Where(k => k.OnlyInforms).Select(k => k.Kind)];

    public int[] OneEach { get; } = [.. KindCatalogue.All.Where(k => k.OneEach).Select(k => k.Kind)];

    public int[] AlwaysNew { get; } = [.. KindCatalogue.All.Where(k => k.AlwaysNew).Select(k => k.Kind)];

    public bool Agrees(int kind, WhoMayAct who) => KindCatalogue.Of(kind).Agrees(who);

    public string PushTitleAr(Notification notification, int count)
    {
        KindDefinition kind = KindCatalogue.Of(notification.Kind);
        return kind.OnLockedScreen ?? kind.TitleAr(notification, count);
    }
}
