namespace Kitchen.Infrastructure.Access;

/// <summary>One request that <see cref="KitchenRequestOnce"/> already did, by its <c>Idempotency-Key</c>. A technical record, not
/// business data: no read, export or audit log shows it, because <see cref="Answer"/> holds the money unredacted.</summary>
internal sealed class HandledRequest
{
    public const int StepMaxLength = 60;
    public const int FingerprintLength = 64;

    public required Guid Key { get; init; }
    public required Guid EmployeeId { get; init; }

    /// <summary>One of <see cref="KitchenSteps"/>.</summary>
    public required string Step { get; init; }

    /// <summary>SHA-256 (hex) of everything the request asked for.</summary>
    public required string Fingerprint { get; init; }

    /// <summary>The first answer, as JSON.</summary>
    public required string Answer { get; init; }

    public required DateTime AtUtc { get; init; }
}
