using Inventory.Domain.Enums;
using SharedKernel;

namespace Inventory.Domain.Returns;

/// <summary>FR-RET-001 (D-INV-003d). Exactly one of <see cref="BeneficiaryId"/>/
/// <see cref="SupplierId"/> is set, matching <see cref="Direction"/> - enforced here at
/// construction and again by this session's own database CHECK constraint (belt and suspenders,
/// matching the source's own <c>CK_Ret_DirectionParty</c>). <see cref="PerformedByEmployeeId"/> is
/// a bare <c>Guid</c>, no navigation to Hr (FR-INT-INV-001).</summary>
internal sealed class StockReturn : Entity, IAuditable
{
    private StockReturn()
    {
    }

    private StockReturn(
        string returnNumber, ReturnDirection direction, Guid? beneficiaryId, Guid? supplierId, Guid warehouseId,
        DateOnly returnDate, string reason, Guid performedByEmployeeId, Guid? sourceDistributionId, string? notes)
    {
        ReturnNumber = returnNumber;
        Direction = direction;
        BeneficiaryId = beneficiaryId;
        SupplierId = supplierId;
        WarehouseId = warehouseId;
        ReturnDate = returnDate;
        Reason = reason;
        Status = ReturnStatus.Draft;
        PerformedByEmployeeId = performedByEmployeeId;
        SourceDistributionId = sourceDistributionId;
        Notes = notes;
    }

    public string ReturnNumber { get; private set; } = null!;
    public ReturnDirection Direction { get; private set; }
    public Guid? BeneficiaryId { get; private set; }
    public Guid? SupplierId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public DateOnly ReturnDate { get; private set; }
    public string Reason { get; private set; } = null!;
    public ReturnStatus Status { get; private set; }
    public Guid PerformedByEmployeeId { get; private set; }
    public Guid? SourceDistributionId { get; private set; }
    public string? Notes { get; private set; }

    public static StockReturn Create(
        string returnNumber, ReturnDirection direction, Guid? beneficiaryId, Guid? supplierId, Guid warehouseId,
        DateOnly returnDate, string reason, Guid performedByEmployeeId, Guid? sourceDistributionId, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(returnNumber);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        if (warehouseId == Guid.Empty)
        {
            throw new ArgumentException("Warehouse id is required.", nameof(warehouseId));
        }

        if (performedByEmployeeId == Guid.Empty)
        {
            throw new ArgumentException("Performed-by employee id is required.", nameof(performedByEmployeeId));
        }

        bool directionMatchesParty = direction switch
        {
            ReturnDirection.FromBeneficiary => beneficiaryId is { } b && b != Guid.Empty && supplierId is null,
            ReturnDirection.ToSupplier => supplierId is { } s && s != Guid.Empty && beneficiaryId is null,
            _ => false,
        };

        if (!directionMatchesParty)
        {
            throw new ArgumentException("Exactly one of beneficiary or supplier must be set, matching the direction.", nameof(direction));
        }

        return new StockReturn(returnNumber, direction, beneficiaryId, supplierId, warehouseId, returnDate, reason, performedByEmployeeId, sourceDistributionId, notes);
    }
}
