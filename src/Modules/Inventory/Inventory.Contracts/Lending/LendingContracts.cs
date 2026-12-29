using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Lending;

// ---------------------------------------------------------------- units (L2)

/// <summary>The lending a unit is out on (null when in a warehouse). #245: the names are another module's: null for a caller
/// without <c>Inventory.Beneficiaries.View</c>, and <see cref="MemberNameAr"/> also when the loan names no member.</summary>
public sealed record UnitHolder(
    Guid LendingId, string LendingNumber, Guid FamilyId, Guid? BeneficiaryId, DateOnly LentOn, string PeriodType, DateOnly? ExpectedReturnDate,
    string? FamilyNumber = null, string? FamilyNameAr = null, string? MemberNameAr = null);

/// <summary><see cref="UnitValue"/> is null for a caller without <c>Inventory.Reports.View</c> (association_docs#249).</summary>
public sealed record LendableUnitSummary(
    Guid Id, string UnitNumber, Guid ProductId, string ProductNameAr, Guid? SourceDocumentId, Guid? SupplierId, Guid? WarehouseId,
    string? SerialNumber, string Status, string StatusAr, string Condition, string ConditionAr, DateOnly AcquiredOn,
    int TimesLent, decimal? UnitValue, UnitHolder? Holder);

/// <summary>INV3: the unit's source is the PR or OB line that brought it in (replaces the batch / receipt id).
/// #245: <see cref="RetirementRequestId"/> is the request it waits for (PendingRetirement only); <see cref="CanBeFound"/>: it was
/// retired as lost, so «عُثر عليه» brings it back.</summary>
public sealed record LendableUnitDetail(
    LendableUnitSummary Unit, Guid? SourceDocumentId, string? SourceDocumentNumber, string? Notes,
    Guid? RetirementRequestId = null, string? RetirementNumber = null, bool CanBeFound = false);

public sealed record UnitEventItem(
    Guid Id, DateTime OccurredAtUtc, string EventType, string EventTypeAr, string? StatusBefore, string StatusAfter,
    string? ConditionBefore, string ConditionAfter, Guid? WarehouseIdBefore, Guid? WarehouseId, Guid? FamilyId,
    Guid? BeneficiaryId, string? DocumentType, Guid? DocumentId, string? DocumentNumber, string? Note, Guid? ByEmployeeId,
    string? FamilyNameAr = null);

/// <summary>GET /api/inventory/lendable-units - the standard <c>warehouseId</c> + <c>supplierId</c> pair (§2.7), 0-based paging
/// (size ≤ 200, default 20). <see cref="Status"/>/<see cref="Condition"/> are enum names; a Voided unit is never listed (R4).</summary>
public sealed record GetLendableUnitsQuery(
    Guid? ProductId, string? Status, string? Condition, Guid? WarehouseId, Guid? SupplierId, string? Search, int? Page, int? PageSize)
    : IQuery<IReadOnlyList<LendableUnitSummary>>;

public sealed record UnitFacets(int Total, IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Facets);

public sealed record GetLendableUnitFacetsQuery(
    Guid? ProductId, string? Status, string? Condition, Guid? WarehouseId, Guid? SupplierId, string? Search) : IQuery<UnitFacets>;

public sealed record GetLendableUnitQuery(Guid Id) : IQuery<LendableUnitDetail>;

public sealed record GetLendableUnitHistoryQuery(Guid Id, int? Page, int? PageSize) : IQuery<IReadOnlyList<UnitEventItem>>;

/// <summary>«تسجيل أجهزة» (plan §2b): INV3 creates and submits an opening balance (OB) with these serials - one Available unit
/// per piece, +Count on the ledger. <see cref="UnitValue"/> is the OB rate (default 0). <see cref="AcquiredOn"/> is the OB
/// posting date (≤ today, default today). INV3-W AF-6: register works again for an item that already has units or stock
/// history in the warehouse (the OB history rule is skipped for register only; a hand-made OB keeps it).</summary>
public sealed record RegisterLendableUnitsCommand(
    Guid ProductId, Guid WarehouseId, int Count, string Condition, IReadOnlyList<string>? SerialNumbers, string? Notes,
    DateOnly? AcquiredOn = null, decimal? UnitValue = null)
    : ICommand<IReadOnlyList<Guid>>;

public sealed record SetUnitMaintenanceCommand(Guid Id, bool UnderMaintenance, string Note) : ICommand;

public sealed record ChangeUnitConditionCommand(Guid Id, string Condition, string Note) : ICommand;


// ---------------------------------------------------------------- lendings (L3)

public sealed record LendingItemDetail(
    Guid Id, Guid UnitId, string UnitNumber, Guid ProductId, string ProductNameAr, string? SerialNumber, string ConditionOut,
    string ConditionOutAr, string? NotesOut, DateOnly? ReturnedOn, string? Outcome, string? OutcomeAr, Guid? ReturnId,
    string? ReturnNumber, string? ConditionIn, string? ConditionInAr, string UnitStatus, string UnitStatusAr, bool IsOpen);

public sealed record PeriodChangeItem(
    Guid Id, string ChangeType, string ChangeTypeAr, string OldPeriodType, DateOnly? OldDate, string NewPeriodType, DateOnly? NewDate,
    string Reason, Guid ByEmployeeId, DateTime AtUtc);

public sealed record LendingReturnSummary(Guid Id, string Number, DateOnly ReturnedOn, string ReturnedByName, Guid WarehouseId, int Lines);

public sealed record LendingAttachmentItem(Guid Id, string Kind, string OriginalName, string ContentType, long SizeBytes, DateTime UploadedAtUtc);

/// <summary>D8, owner review R7: <see cref="IsOverdue"/> / <see cref="IsDueSoon"/> / <see cref="IsOpenFollowUp"/> are
/// computed against the organisation's today (Cairo), never stored. Overdue is Fixed only.
/// #243: the family's number, name and phone and the member's name are another module's: null for a caller without
/// <c>Inventory.Beneficiaries.View</c>. <see cref="Devices"/>: what is still out, or waits in the draft; empty when all came back.</summary>
public sealed record LendingSummary(
    Guid Id, string Number, Guid FamilyId, Guid? BeneficiaryId, Guid WarehouseId, string Purpose,
    string PeriodType, string PeriodTypeAr, DateOnly LentOn, DateOnly? ExpectedReturnDate, DateOnly? ActualEndDate, string Status,
    string StatusAr, int UnitCount, int OpenUnitCount, bool IsOverdue, bool IsDueSoon, bool IsOpenFollowUp, int? DaysOut,
    bool IsHistorical, string ReceiverName, string? ReceiverPhone, DateTime? HandedOverAtUtc, bool IsOpening = false,
    Guid? CreatedByEmployeeId = null, DateTime? CreatedAtUtc = null, string? FamilyNumber = null, string? FamilyNameAr = null,
    string? FamilyPhone = null, string? MemberNameAr = null, IReadOnlyList<LendingDevice>? Devices = null);

/// <summary>#243: the devices of one item on a loan that did not come back yet.</summary>
public sealed record LendingDevice(string NameAr, int Count);

public sealed record LendingDetail(
    LendingSummary Lending, string? ReceiverNationalId, Guid? PledgeAttachmentId, Guid CreatedByEmployeeId,
    Guid? HandedOverByEmployeeId, string? CancelReason, string? Notes, Guid? MergedFromFamilyId,
    IReadOnlyList<LendingItemDetail> Items, IReadOnlyList<PeriodChangeItem> PeriodChanges, IReadOnlyList<LendingReturnSummary> Returns,
    IReadOnlyList<LendingAttachmentItem> Attachments, IReadOnlyList<Needs.DocumentNeedChip>? Needs = null);

/// <summary><see cref="Due"/>: <c>overdue</c> | <c>dueSoon</c> | <c>openFollowUp</c> | <c>now</c> (#243: all three, the most
/// urgent first unless sorted). <see cref="Open"/>: devices still out, or not. From/To bound <c>LentOn</c>.
/// <see cref="Sort"/>: the report's column key, <c>-</c> before it for descending; none = newest first.</summary>
public sealed record GetLendingsQuery(
    string? Status, string? PeriodType, string? Due, Guid? WarehouseId, Guid? SupplierId, Guid? FamilyId, Guid? ProductId,
    DateOnly? From, DateOnly? To, string? Search, int? Page, int? PageSize, string? Sort = null,
    bool? CreatedByMe = null, bool? Open = null) : IQuery<IReadOnlyList<LendingSummary>>;

public sealed record GetLendingQuery(Guid Id) : IQuery<LendingDetail>;

/// <summary>A lending's timeline: its own steps plus every unit event raised under it, newest last.</summary>
public sealed record LendingTimelineItem(DateTime AtUtc, string Kind, string KindAr, string? UnitNumber, string? DocumentNumber, string? Note, Guid? ByEmployeeId);

public sealed record GetLendingTimelineQuery(Guid Id) : IQuery<IReadOnlyList<LendingTimelineItem>>;

/// <summary>R3: <see cref="Warnings"/> carries «المستفيد موقوف» for a suspended household (warning-only, like distributions).</summary>
public sealed record LendingCreated(Guid Id, string Number, IReadOnlyList<string> Warnings);

/// <summary>D2 target + D4b period. <see cref="ExpectedReturnDate"/> null on a Fixed lending = prefilled from the product's
/// <c>DefaultLoanDays</c> or the <c>Lending.DefaultPeriodDays</c> setting (D8). <see cref="IsHistorical"/> (R2) needs
/// Lending.Manage (APPROVALS-REMOVED).</summary>
public sealed record CreateLendingCommand(
    Guid FamilyId, Guid? BeneficiaryId, Guid WarehouseId, string Purpose, string PeriodType, DateOnly? LentOn,
    DateOnly? ExpectedReturnDate, string ReceiverName, string? ReceiverNationalId, string? ReceiverPhone, bool IsHistorical,
    string? Notes, IReadOnlyList<Guid>? UnitIds) : ICommand<LendingCreated>;

/// <summary>LR-FIX-1 «قرض قائم» (owner decision): devices already with a household when the system started. Creates
/// <see cref="Count"/> units of <see cref="ProductId"/> directly on loan (no stock row, no ledger row), the lending handed
/// over at <see cref="LentOn"/> (≤ today). Lending.Manage (APPROVALS-REMOVED). <see cref="WarehouseId"/> is where the units
/// come back to on return; <see cref="SupplierId"/> the donor (optional).</summary>
public sealed record CreateOpeningLendingCommand(
    Guid FamilyId, Guid? BeneficiaryId, Guid WarehouseId, Guid ProductId, Guid? SupplierId, int Count,
    IReadOnlyList<string>? SerialNumbers, string Condition, decimal? UnitValue, string Purpose, string PeriodType, DateOnly LentOn,
    DateOnly? ExpectedReturnDate, string ReceiverName, string? ReceiverNationalId, string? ReceiverPhone, string? Notes)
    : ICommand<LendingCreated>;

public sealed record UpdateLendingCommand(
    Guid Id, Guid? BeneficiaryId, string Purpose, string PeriodType, DateOnly? LentOn, DateOnly? ExpectedReturnDate,
    string ReceiverName, string? ReceiverNationalId, string? ReceiverPhone, string? Notes) : ICommand<IReadOnlyList<string>>;

public sealed record AddLendingItemCommand(Guid LendingId, Guid UnitId, string? Notes) : ICommand<Guid>;

public sealed record RemoveLendingItemCommand(Guid ItemId) : ICommand;

public sealed record CancelLendingCommand(Guid Id, string Reason) : ICommand;

/// <summary>R2: <see cref="LentOn"/> defaults to the organisation's today; ≤ today; ≥ every unit's acquisition date.</summary>
public sealed record HandOverLendingCommand(Guid Id, DateOnly? LentOn) : ICommand;

/// <summary>D9: <see cref="ChangeType"/> <c>Extend</c> | <c>ToOpen</c> | <c>SetEndDate</c>; reason required.</summary>
public sealed record ChangeLendingPeriodCommand(Guid Id, string ChangeType, DateOnly? NewDate, string Reason) : ICommand;

public sealed record UploadLendingAttachmentCommand(string OwnerType, Guid OwnerId, string Kind, byte[] Content, string OriginalFileName) : ICommand<Guid>;

public sealed record LendingFile(byte[] Content, string ContentType, string FileName);

public sealed record GetLendingAttachmentFileQuery(Guid AttachmentId) : IQuery<LendingFileRef>;

public sealed record LendingFileRef(string FullPath, string ContentType, string FileName);

/// <summary>«إقرار استلام عهدة» (plan §10), printed from the Draft (or later).</summary>
public sealed record GetLendingPledgePdfQuery(Guid Id) : IQuery<LendingFile>;

/// <summary>D8: the wizard's prefill for a Fixed period.</summary>
public sealed record GetLendingPeriodDefaultQuery(IReadOnlyList<Guid> ProductIds) : IQuery<LendingPeriodDefault>;

public sealed record LendingPeriodDefault(int Days, int DueSoonDays, bool PledgeRequired);

// ---------------------------------------------------------------- returns (L4)

/// <summary>One open lending line coming back. <see cref="Outcome"/>: <c>ToStock</c> | <c>ToMaintenance</c> |
/// <c>ToRetirement</c> | <c>Lost</c>.</summary>
public sealed record ReturnLineInput(Guid LendingItemId, string ConditionIn, string Outcome, string? Note);

public sealed record RecordLendingReturnCommand(
    Guid LendingId, DateOnly ReturnedOn, string ReturnedByName, Guid WarehouseId, string? Notes, IReadOnlyList<ReturnLineInput> Lines)
    : ICommand<LendingReturnCreated>;

/// <summary>D14: <see cref="RetirementRequestId"/> is the Pending request the ToRetirement / Lost lines created.</summary>
public sealed record LendingReturnCreated(Guid Id, string Number, string LendingStatus, Guid? RetirementRequestId, string? RetirementNumber);

public sealed record LendingReturnLineDetail(
    Guid LendingItemId, Guid UnitId, string UnitNumber, string ProductNameAr, string ConditionOut, string ConditionIn, string ConditionInAr,
    string Outcome, string OutcomeAr, string? Note);

public sealed record LendingReturnDetail(
    Guid Id, string Number, Guid LendingId, string LendingNumber, Guid FamilyId, DateOnly ReturnedOn, string ReturnedByName,
    Guid WarehouseId, Guid ReceivedByEmployeeId, string? Notes, IReadOnlyList<LendingReturnLineDetail> Lines);

public sealed record GetLendingReturnQuery(Guid Id) : IQuery<LendingReturnDetail>;

/// <summary>«إيصال استلام مرتجع» (plan §10).</summary>
public sealed record GetLendingReturnReceiptPdfQuery(Guid Id) : IQuery<LendingFile>;

// ---------------------------------------------------------------- retirement (L5)

/// <summary>INV3: a quantity line is an item and a quantity in its stock unit (no batch).</summary>
public sealed record RetirementQuantityLine(Guid ProductId, decimal Quantity);

public sealed record CreateRetirementRequestCommand(
    Guid WarehouseId, string Reason, string? Details, string? DisposalMethod, IReadOnlyList<Guid>? UnitIds,
    IReadOnlyList<RetirementQuantityLine>? Lines) : ICommand<Guid>;

public sealed record DecideRetirementCommand(Guid Id, bool Approve, string? Note, string? DisposalMethod) : ICommand;

public sealed record CancelRetirementCommand(Guid Id) : ICommand;

/// <summary>The value of a request and of its lines is null for a caller without <c>Inventory.Reports.View</c> (association_docs#249).
/// #245: <see cref="UnitStatus"/> and <see cref="Condition"/> are the device's as it is now; null on a quantity line.</summary>
public sealed record RetirementLineDetail(
    Guid Id, Guid? UnitId, string? UnitNumber, Guid ProductId, string ProductNameAr, decimal Quantity,
    string? PreviousUnitStatus, decimal? UnitValueSnapshot, bool IsLost = false, string? SerialNumber = null,
    string? UnitStatus = null, string? UnitStatusAr = null, string? Condition = null, string? ConditionAr = null);

/// <summary>#245: one item of a request and how many of it.</summary>
public sealed record RetirementItemCount(string NameAr, decimal Quantity);

public sealed record RetirementSummary(
    Guid Id, string Number, Guid WarehouseId, string Reason, string ReasonAr, string? DisposalMethod, string? DisposalMethodAr,
    string Status, string StatusAr, Guid RequestedByEmployeeId, DateTime RequestedAtUtc, Guid? DecidedByEmployeeId, DateTime? DecidedAtUtc,
    int Lines, decimal? TotalValue, Guid? SourceReturnId, bool CanDecide, bool HasLostLines = false, bool IsMine = false,
    string? Details = null, IReadOnlyList<RetirementItemCount>? Items = null);

/// <summary>#245: <see cref="SourceLendingId"/> is the loan whose return raised the request, when the caller may see it.</summary>
public sealed record RetirementDetail(
    RetirementSummary Request, string? Details, string? DecisionNote, IReadOnlyList<RetirementLineDetail> Lines,
    Guid? SourceLendingId = null, string? SourceLendingNumber = null, IReadOnlyList<LendingAttachmentItem>? Attachments = null);

/// <summary><see cref="Search"/> (#245): the request's number, or the number, serial or item name of what is in it.</summary>
public sealed record GetRetirementRequestsQuery(
    string? Status, string? Reason, Guid? WarehouseId, DateOnly? From, DateOnly? To, int? Page, int? PageSize, string? Sort = null,
    string? Search = null)
    : IQuery<IReadOnlyList<RetirementSummary>>;

public sealed record GetRetirementRequestQuery(Guid Id) : IQuery<RetirementDetail>;

/// <summary>LR-FIX-1 «عُثر عليه»: a device retired as lost comes back to <see cref="WarehouseId"/> as Available (or
/// UnderMaintenance when <see cref="Condition"/> is Damaged), stock +1.</summary>
public sealed record MarkLendableUnitFoundCommand(Guid Id, Guid WarehouseId, string Condition, string Note) : ICommand;

public sealed record MarkLendableUnitFoundRequest(Guid WarehouseId, string Condition, string Note);

// ---------------------------------------------------------------- reports (L7)

/// <summary>RP1 «لوحة الإعارة» KPIs and its three follow-up lists (receiver phone - D10: staff call them). The first seven count
/// devices, and requests; #243: the last three count the loans of the three lists, all of them (a list stops at 50).</summary>
public sealed record LendingDashboard(
    int Available, int OnLoan, int OpenEnded, int Overdue, int DueSoon, int UnderMaintenance, int PendingRetirementRequests,
    IReadOnlyList<LendingDashboardRow> OverdueList, IReadOnlyList<LendingDashboardRow> DueSoonList, IReadOnlyList<LendingDashboardRow> OpenFollowUpList,
    int OverdueLoans = 0, int DueSoonLoans = 0, int OpenFollowUpLoans = 0);

public sealed record LendingDashboardRow(
    Guid LendingId, string Number, Guid FamilyId, string? FamilyNumber, string? FamilyNameAr, string ReceiverName, string? ReceiverPhone,
    DateOnly LentOn, DateOnly? ExpectedReturnDate, int OpenUnits, int DaysOut, string? FamilyPhone = null, string? ContactPhone = null);

public sealed record GetLendingDashboardQuery(Guid? WarehouseId, Guid? ProductId) : IQuery<LendingDashboard>;

/// <summary>RP7 «سجل إعارات الصنف»: every loan of every unit of a product.</summary>
public sealed record ProductLendingHistoryRow(
    Guid LendingId, string LendingNumber, Guid UnitId, string UnitNumber, Guid FamilyId, DateOnly LentOn, DateOnly? ReturnedOn, int Days,
    string ConditionOut, string ConditionOutAr, string? ConditionIn, string? ConditionInAr, string? Outcome, string? OutcomeAr);

public sealed record GetProductLendingHistoryQuery(Guid ProductId, DateOnly? From, DateOnly? To, int? Page, int? PageSize)
    : IQuery<IReadOnlyList<ProductLendingHistoryRow>>;

public sealed record GetSupplierLendableUnitsQuery(Guid SupplierId) : IQuery<SupplierLendingUnits>;

/// <summary>RP4 «استخدام الأجهزة» (plan §9): per lendable product in the caller's scope - units, how many on loan now (and the
/// share), times lent, the loans handed over in the range and their average length (closed lines only; null with none).</summary>
public sealed record LendingUtilisationRow(
    Guid ProductId, string ProductNameAr, int Units, int Available, int OnLoan, int UnderMaintenance, int Retired, decimal OnLoanPercent,
    int TimesLent, int LoansInRange, decimal? AverageLoanDays);

public sealed record GetLendingUtilisationQuery(Guid? ProductId, Guid? WarehouseId, DateOnly? From, DateOnly? To)
    : IQuery<IReadOnlyList<LendingUtilisationRow>>;

/// <summary>RP6 «الأجهزة حسب المتبرع» (plan §9): per donor - units, available, on loan, retired, times lent, households served
/// (a count only). Units with no donor are one row with a null supplier («غير منسوب»).</summary>
public sealed record LendingByDonorRow(
    Guid? SupplierId, string? SupplierNameAr, int Units, int Available, int OnLoan, int Retired, int TimesLent, int HouseholdsServed);

public sealed record GetLendingByDonorQuery(Guid? SupplierId, Guid? WarehouseId) : IQuery<IReadOnlyList<LendingByDonorRow>>;
