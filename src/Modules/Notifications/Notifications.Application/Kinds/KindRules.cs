using Notifications.Infrastructure.Check;

namespace Notifications.Application.Kinds;

internal sealed class KindRules : IKindRules
{
    public int[] OnlyInform { get; } = [.. KindCatalogue.All.Where(k => k.OnlyInforms).Select(k => k.Kind)];
}
