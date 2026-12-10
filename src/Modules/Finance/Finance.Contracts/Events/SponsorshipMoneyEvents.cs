using BuildingBlocks.Events;

namespace Finance.Contracts.Events;

/// <summary>
/// INT-1. Raised by the sponsorship engine (Beneficiaries, <c>spn</c>) when «تأكيد» confirms a sponsor's payment. Finance's
/// handler records a system Draft income on <see cref="FundId"/> under «كفالات», source = the sponsor, linked by
/// <see cref="PaymentId"/> (<c>SourceSponsorshipDocumentId</c>) - a replay finds it and does nothing. The accountant picks
/// the account and posts it; amount and fund stay as the sponsorship set them. A confirmed payment can't be undone in the
/// engine, so there is no cancel event.
/// <para>
/// Declared by the consumer. IDs and primitives only. <b>Once shipped, never rename this type, move its namespace or
/// assembly, or remove a property</b> (K0); only adding a nullable property is safe.
/// </para>
/// </summary>
public sealed record SponsorPaymentConfirmed(
    Guid EventId, DateTimeOffset OccurredAtUtc,
    Guid PaymentId, string PaymentNumber, Guid SponsorshipId, string SponsorshipNumber, Guid FundId, Guid SponsorSupplierId,
    decimal Amount, DateOnly PaidOn, string? Reference) : IIntegrationEvent;

/// <summary>
/// INT-1. Raised by the sponsorship engine when a CASH disbursement order is executed (goods leave through Inventory, never
/// Finance). Finance records a system Draft expense on <see cref="FundId"/> under «صرف كفالات», linked by
/// <see cref="OrderId"/>; the payee is the order's one family (<see cref="PayeeFamilyId"/>) or one sponsor recipient
/// (<see cref="PayeeSupplierId"/>), else none. An executed order can't be undone in the engine. Same shipping rule.
/// </summary>
public sealed record SponsorOrderExecuted(
    Guid EventId, DateTimeOffset OccurredAtUtc,
    Guid OrderId, string OrderNumber, Guid SponsorshipId, string SponsorshipNumber, Guid FundId, decimal Total, DateOnly Date,
    Guid? PayeeFamilyId, Guid? PayeeSupplierId, int LineCount) : IIntegrationEvent;
