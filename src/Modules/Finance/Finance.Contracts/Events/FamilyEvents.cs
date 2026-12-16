using BuildingBlocks.Events;

namespace Finance.Contracts.Events;

/// <summary>
/// FAM-A4 (FAMILIES-PLAN §4.4): members left <see cref="FromFamilyId"/> for <see cref="ToFamilyId"/> (a move, or a split
/// into a new family). Published by Beneficiaries in the restructure's own transaction (the outbox); consumed by Finance,
/// which retargets the Draft, Active and Suspended sponsorships naming one of <see cref="MemberIds"/> - only where the
/// sponsorship's family is still <see cref="FromFamilyId"/> (FAM-A0 R3), so a late or replayed event never moves a
/// sponsorship back. Declared by the consumer (the <c>VendorReceiptConfirmed</c> convention; FAM-A0 R6: no reference
/// cycle). <b>Never rename this type, move its namespace or assembly, or remove a property</b> - the outbox stores the
/// assembly-qualified name (K0). Ids and primitives only. <see cref="FamilyEventId"/> is the source family's
/// <c>ben.FamilyEvents</c> row.
/// <para><b>REVIEW-2026-12 (M1): no longer published and no handler.</b> The old Finance sponsorships it retargeted are gone
/// (SPN-REMOVE), and the sponsorship engine refuses a move while a moved member has a live need, so nothing follows a moved
/// member any more. Kept compiled for rows already in the outbox (K0).</para>
/// </summary>
[Obsolete("REVIEW-2026-12 (M1): no longer published; kept only so old outbox rows still resolve (K0).")]
public sealed record FamilyMembersMoved(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid FamilyEventId, IReadOnlyList<Guid> MemberIds, Guid FromFamilyId, Guid ToFamilyId)
    : IIntegrationEvent;

/// <summary>
/// FAM-A4 (FAMILIES-PLAN §4.5): family <see cref="FromFamilyId"/> was merged into <see cref="IntoFamilyId"/> (it is now
/// inactive, with <c>MergedIntoId</c>). Finance retargets the source's Draft, Active and Suspended sponsorships - only
/// where the sponsorship's family is still <see cref="FromFamilyId"/>. Same rules as <c>FamilyMembersMoved</c>:
/// never renamed, moved or shrunk; ids only.
/// </summary>
public sealed record FamilyMerged(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid FamilyEventId, Guid FromFamilyId, Guid IntoFamilyId) : IIntegrationEvent;
