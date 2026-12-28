using BuildingBlocks.Events;

namespace Finance.Contracts.Events;

/// <summary>SPN (sponsorship engine): a program asked for its pocket. Finance makes it with <see cref="FundId"/> - the id the program
/// already holds - code <see cref="Code"/> and name <see cref="NameAr"/>, inside the fund that serves the sponsorships. Raised again
/// when the program's name changes: a pocket already there takes the name. Declared by the consumer. Never rename, move or
/// shrink it (K0) - only add nullable properties.</summary>
public sealed record SponsorshipFundRequested(Guid EventId, DateTimeOffset OccurredAtUtc, Guid FundId, string Code, string NameAr) : IIntegrationEvent;
