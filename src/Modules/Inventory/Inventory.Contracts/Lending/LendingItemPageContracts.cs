using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Lending;

/// <summary>INV3 (plan §2b): the lending item page header. <see cref="TotalValue"/> = Σ the item's stock value in the caller's
/// warehouses (moving average × units in stock); null for a caller without <c>Inventory.Reports.View</c> (association_docs#249).</summary>
public sealed record LendingItemHeader(
    Guid ItemId, string Code, string NameAr, Guid ItemGroupId, string? ItemGroupNameAr, IReadOnlyList<string> VariantValuesAr,
    int? DefaultLoanDays, decimal? TotalValue);

/// <summary>Unit counts (Voided excluded). <see cref="Lost"/> = units reported lost on a loan and not yet retired (no
/// warehouse, PendingRetirement). Overdue / due soon / open-ended count open loan lines, as the lending dashboard does.</summary>
public sealed record LendingItemKpis(
    int Total, int Available, int OnLoan, int Overdue, int DueSoon, int OpenEnded, int UnderMaintenance, int PendingRetirement,
    int Retired, int Lost, int TimesLent, decimal? AverageLoanDays);

public sealed record LendingItemRetirement(
    Guid Id, string Number, string Status, string StatusAr, string Reason, string ReasonAr, int Units, DateTime RequestedAtUtc, DateTime? DecidedAtUtc);

public sealed record LendingItemDonor(Guid? SupplierId, string? SupplierNameAr, int Units, IReadOnlyDictionary<string, int> ByStatus);

public sealed record LendingItemOverview(
    LendingItemHeader Header, LendingItemKpis Kpis, IReadOnlyList<LendingItemRetirement> Retirements, IReadOnlyList<LendingItemDonor> Donors);

public sealed record GetLendingItemOverviewQuery(Guid ItemId) : IQuery<LendingItemOverview>;

/// <summary>A unit event of the item's timeline (newest first) - the unit's own event row plus its unit number.</summary>
public sealed record LendingItemEvent(Guid UnitId, string UnitNumber, UnitEventItem Event);

public sealed record GetLendingItemEventsQuery(Guid ItemId, int? Page, int? PageSize) : IQuery<IReadOnlyList<LendingItemEvent>>;

/// <summary>D18: one (item, warehouse) whose balance differs from its in-warehouse units.</summary>
public sealed record LendingReconcileRow(Guid ItemId, string ItemCode, Guid WarehouseId, decimal Balance, int Units);

public sealed record GetLendingReconcileQuery : IQuery<IReadOnlyList<LendingReconcileRow>>;
