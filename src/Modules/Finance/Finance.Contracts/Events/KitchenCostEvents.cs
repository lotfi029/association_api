using BuildingBlocks.Events;

namespace Finance.Contracts.Events;

/// <summary>
/// KOC. Raised by Kitchen when a «تكلفة أخرى» is added to a production request (or sent again after its expense was
/// rejected, cancelled or reversed). Finance's handler records a system Draft expense on the line's fund (else the Kitchen fund) under
/// «تكاليف تشغيل المطبخ», with <see cref="ExpenseId"/> as its id - a replay finds it and does nothing. The finance manager
/// picks the account and submits; the approval checks the balance.
/// <para>
/// Declared by the consumer. IDs and primitives only. <b>Once shipped, never rename this type, move its namespace or
/// assembly, or remove a property</b> (K0); only adding a nullable property is safe.
/// </para>
/// <para>REVIEW-2026-12 (L1): <see cref="KitchenId"/> (always <c>Guid.Empty</c>) and <see cref="SeasonId"/> (always null) are
/// left over from kitchens and seasons; <see cref="RequestId"/> / <see cref="RequestNumber"/> carry the production LINE.</para>
/// </summary>
public sealed record KitchenOtherCostRecorded(
    Guid EventId, DateTimeOffset OccurredAtUtc,
    Guid CostId, Guid ExpenseId, Guid KitchenId, Guid? SeasonId, Guid RequestId, string RequestNumber, string CostNameAr,
    decimal Amount, DateOnly Date, string? Notes, Guid? FundId = null) : IIntegrationEvent;

/// <summary>KOC. The kitchen changed a cost whose expense is still a Draft: Finance updates its amount and texts; any other
/// state is flagged <c>NeedsReview</c>. INT-2: <see cref="FundId"/> is set only when the line moved to another
/// fund - a Draft moves to it, a submitted expense is flagged; null leaves the document on the fund it has. Same shipping rule.</summary>
public sealed record KitchenOtherCostChanged(
    Guid EventId, DateTimeOffset OccurredAtUtc,
    Guid CostId, Guid ExpenseId, string RequestNumber, string CostNameAr, decimal Amount, string? Notes, Guid? FundId = null) : IIntegrationEvent;

/// <summary>KOC. The kitchen removed a cost (or deleted its request): Finance cancels a Draft or Pending expense, flags an
/// approved one <c>NeedsReview</c>. Same shipping rule.</summary>
public sealed record KitchenOtherCostRemoved(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid CostId, Guid ExpenseId, string RequestNumber, string? Reason) : IIntegrationEvent;
