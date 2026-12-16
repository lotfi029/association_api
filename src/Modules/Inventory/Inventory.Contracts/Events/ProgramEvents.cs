using BuildingBlocks.Events;

namespace Inventory.Contracts.Events;

/// <summary>SE-3 (sponsor engine): an approved goods order of a Finance program asks for one Draft stock issue per
/// (family, person, warehouse) group. Declared by the consumer (Inventory); Finance enqueues it in the approval's own save.
/// <see cref="GroupId"/> is the issue's external reference (<c>ExternalRefType = "ProgramOrder"</c>), so a replay is a no-op.
/// Never rename, move or shrink it (K0) - only add nullable properties.
/// <see cref="SourceType"/> (SPN, sponsorship engine): the external reference type of the issue - null = <c>ProgramOrder</c>;
/// the sponsorship engine sends <c>SponsorOrder</c>.</summary>
public sealed record ProgramGoodsIssueRequested(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid ProgramId, Guid OrderId, string OrderNumber, Guid GroupId, Guid FamilyId,
    Guid? BeneficiaryId, Guid WarehouseId, DateOnly PostingDate, IReadOnlyList<ProgramGoodsIssueLine> Lines,
    string? SourceType = null, Guid? SupplierId = null) : IIntegrationEvent;

public sealed record ProgramGoodsIssueLine(Guid ItemId, decimal Quantity);

/// <summary>SE-4: a sponsor brought goods for a Finance program (in-kind supply) - Inventory makes one Draft donation receipt
/// (supplier = the sponsor) into <see cref="WarehouseId"/> at <see cref="UnitValue"/>. <see cref="ContributionId"/> is its
/// external reference (<c>ExternalRefType = "ProgramDonation"</c>), so a replay is a no-op. Never rename, move or shrink it
/// (K0) - only add nullable properties.
/// <para><b>REVIEW-2026-12 (M1): no sender and no handler.</b> The SE programs that sent it were removed (SPN-REMOVE); kept
/// compiled for rows already in the outbox (K0).</para></summary>
[Obsolete("REVIEW-2026-12 (M1): no sender since SPN-REMOVE; kept only so old outbox rows still resolve (K0).")]
public sealed record ProgramGoodsDonated(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid ProgramId, string ProgramNumber, Guid ContributionId, Guid SupplierId,
    Guid WarehouseId, DateOnly PostingDate, Guid ItemId, decimal Quantity, decimal UnitValue) : IIntegrationEvent;
