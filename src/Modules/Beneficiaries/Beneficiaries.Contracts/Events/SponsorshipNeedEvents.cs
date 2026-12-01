using BuildingBlocks.Events;

namespace Beneficiaries.Contracts.Events;

/// <summary>
/// SPM (D-9b, owner S1): Finance created a sponsorship for a «بند كفالة» with «تعليم البند "مكفول"» ticked. Declared by the
/// consumer (Beneficiaries); enqueued in the sponsorship's own transaction. The handler moves the line Open/Waiting →
/// InProgress («مكفول») and never touches InProgress, Fulfilled or Cancelled (M1); idempotent. <b>Never rename, move or
/// shrink this type</b> - the outbox stores its assembly-qualified name (K0).
/// <para>SPN (rebuild): no longer enqueued or handled - the old Finance sponsorships are removed. Kept compiled (K0).</para>
/// </summary>
[Obsolete("SPN rebuild: the old sponsorships are removed; never enqueued.")]
public sealed record SponsorshipNeedSponsored(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid NeedLineId, Guid FamilyId, Guid SponsorshipId, string SponsorshipNumber) : IIntegrationEvent;
