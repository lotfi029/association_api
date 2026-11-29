using BuildingBlocks.Events;

namespace Inventory.Contracts.Events;

/// <summary>SE-3 (sponsor engine): an approved goods order of a Finance program asks for one Draft stock issue per
/// (family, person, warehouse) group. Declared by the consumer (Inventory); Finance enqueues it in the approval's own save.
/// <see cref="GroupId"/> is the issue's external reference (<c>ExternalRefType = "ProgramOrder"</c>), so a replay is a no-op.
/// Never rename, move or shrink it (K0) - only add nullable properties.</summary>
public sealed record ProgramGoodsIssueRequested(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid ProgramId, Guid OrderId, string OrderNumber, Guid GroupId, Guid FamilyId,
    Guid? BeneficiaryId, Guid WarehouseId, DateOnly PostingDate, IReadOnlyList<ProgramGoodsIssueLine> Lines) : IIntegrationEvent;

public sealed record ProgramGoodsIssueLine(Guid ItemId, decimal Quantity);
