using Microsoft.Extensions.Options;
using Notifications.Contracts;

namespace Notifications.Infrastructure.Pushing;

internal sealed class PushKey(IOptions<PushOptions> options) : IPushKey
{
    public string? PublicKey => options.Value.IsOn ? options.Value.PublicKey : null;
}
