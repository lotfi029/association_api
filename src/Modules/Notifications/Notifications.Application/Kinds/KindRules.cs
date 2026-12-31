using Notifications.Domain;
using Notifications.Infrastructure.Check;

namespace Notifications.Application.Kinds;

internal sealed class KindRules : IKindRules
{
    public int[] OnlyInform { get; } = [.. KindCatalogue.All.Where(k => k.OnlyInforms).Select(k => k.Kind)];

    public int[] OneEach { get; } = [.. KindCatalogue.All.Where(k => k.OneEach).Select(k => k.Kind)];

    public bool Agrees(int kind, WhoMayAct who) => KindCatalogue.Of(kind).Agrees(who);

    public string TitleAr(Notification notification, int count) => KindCatalogue.Of(notification.Kind).TitleAr(notification, count);
}
