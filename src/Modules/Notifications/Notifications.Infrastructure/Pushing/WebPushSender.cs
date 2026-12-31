using System.Net;
using System.Text.Json;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Microsoft.Extensions.Options;
using Notifications.Domain;

namespace Notifications.Infrastructure.Pushing;

/// <summary>By the library <c>Lib.Net.Http.WebPush</c>, which seals the message and signs with our key. The HTTP client is made here and not
/// by <c>IHttpClientFactory</c>, which writes each address to the log.</summary>
internal sealed class WebPushSender : IPushSender, IDisposable
{
    /// <summary>For the whole call.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly PushOptions _options;
    private readonly HttpClient _http;
    private readonly PushServiceClient _client;

    public WebPushSender(IOptions<PushOptions> options)
    {
        _options = options.Value;
        // A redirect could lead to a host that is not one of PushServers.
        _http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = Timeout };
        _client = new PushServiceClient(_http) { AutoRetryAfter = false };
    }

    public async Task<int?> SendAsync(PushAddress device, PushMessage message, CancellationToken ct)
    {
        var subscription = new PushSubscription { Endpoint = device.Endpoint };
        subscription.SetKey(PushEncryptionKeyName.P256DH, device.P256dh);
        subscription.SetKey(PushEncryptionKeyName.Auth, device.Auth);
        // One for each push: it holds a signing key, and several are sent at once.
        using var ours = new VapidAuthentication(_options.PublicKey, _options.PrivateKey) { Subject = _options.Subject };
        try
        {
            await _client.RequestPushMessageDeliveryAsync(
                subscription, new Lib.Net.Http.WebPush.PushMessage(JsonSerializer.Serialize(message, JsonSerializerOptions.Web)), ours, ct);
            return (int)HttpStatusCode.Created;
        }
        catch (PushServiceClientException refused)
        {
            return (int)refused.StatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    public void Dispose() => _http.Dispose();
}
