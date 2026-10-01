using System.Text.Json;
using BuildingBlocks.Events;

namespace BuildingBlocks.Outbox;

/// <summary>
/// A staged integration event, written to <c>shared.outbox_messages</c> through the publishing
/// module's own <see cref="Microsoft.EntityFrameworkCore.DbContext"/> (see
/// <see cref="DbContextOutboxExtensions.Outbox"/>) so it commits in the same transaction as the
/// aggregate write that raised it.
/// </summary>
public sealed class OutboxMessage
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Guid Id { get; private set; }
    public string Type { get; private set; } = null!;
    public string Content { get; private set; } = null!;
    public DateTimeOffset OccurredUtc { get; private set; }
    public DateTimeOffset? ProcessedUtc { get; private set; }
    public int Attempts { get; private set; }
    public string? Error { get; private set; }

    private OutboxMessage()
    {
        // EF materialization.
    }

    internal static OutboxMessage From(IIntegrationEvent @event, Type eventType) => new()
    {
        Id = @event.EventId,
        Type = eventType.AssemblyQualifiedName
            ?? throw new InvalidOperationException($"'{eventType}' has no assembly-qualified name."),
        Content = JsonSerializer.Serialize(@event, eventType, JsonOptions),
        OccurredUtc = @event.OccurredAtUtc,
        Attempts = 0,
    };

    public void MarkProcessed(DateTimeOffset processedUtc) => ProcessedUtc = processedUtc;

    /// <summary>RV2 (X-M1): when a failed message may be tried again - null until the first failure.
    /// Retry stays forever (the K0 decision); only WHEN changes. Mapped on <see cref="SharedDbContext"/>
    /// only (the processor's context); the module contexts ignore it - they only ever insert, where it
    /// is null - so no module migration is needed.</summary>
    public DateTimeOffset? NextAttemptUtc { get; private set; }

    public static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(15);

    /// <summary>RV2 (X-M1, N11): exponential backoff - 5 s × 2^(attempts − 1), the exponent clamped to
    /// 8 first, then the delay capped at 15 minutes: 5 s, 10 s, 20 s … 15 min.</summary>
    public static TimeSpan BackoffAfter(int attempts)
    {
        int exponent = Math.Clamp(attempts - 1, 0, 8);
        var delay = TimeSpan.FromSeconds(5 * (1 << exponent));
        return delay > MaxBackoff ? MaxBackoff : delay;
    }

    public void RecordFailure(string error, DateTimeOffset now)
    {
        Attempts++;
        Error = error;
        NextAttemptUtc = now + BackoffAfter(Attempts);
    }
}
