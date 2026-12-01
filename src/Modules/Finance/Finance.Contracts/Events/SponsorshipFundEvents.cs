using BuildingBlocks.Events;

namespace Finance.Contracts.Events;

/// <summary>SPN (sponsorship engine): a sponsorship asked for its own fund. Finance creates it (kind Other) with
/// <see cref="FundId"/> - the id the sponsorship already holds - code <see cref="Code"/> and name <see cref="NameAr"/>.
/// Declared by the consumer. Idempotent: a fund with that id (or that code) already there is a no-op. Never rename, move or
/// shrink it (K0) - only add nullable properties.</summary>
public sealed record SponsorshipFundRequested(Guid EventId, DateTimeOffset OccurredAtUtc, Guid FundId, string Code, string NameAr) : IIntegrationEvent;
