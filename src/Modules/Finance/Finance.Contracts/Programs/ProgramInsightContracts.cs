using BuildingBlocks.Messaging;

namespace Finance.Contracts.Programs;

/// <summary>SE-4: a sponsor brought goods for the program (in-kind supply). Inventory makes a Draft donation receipt into the
/// item's warehouse; the goods count toward the sponsor's commitment once that receipt is submitted. <see cref="UnitValue"/>
/// defaults to the program's price for the item, else its stock value.</summary>
public sealed record RecordGoodsContributionCommand(
    Guid ProgramId, Guid SupplierId, Guid ProgramItemId, decimal Quantity, decimal? UnitValue, DateOnly Date, string? Notes) : ICommand<Guid>;

/// <summary><see cref="Status"/>: Pending (the receipt is not submitted yet), Counted (submitted) or Void (cancelled).</summary>
public sealed record GoodsContributionDto(
    Guid Id, Guid SponsorSupplierId, string SponsorNameAr, Guid ItemId, string ItemNameAr, Guid WarehouseId, string WarehouseNameAr,
    decimal Quantity, decimal UnitValue, decimal Value, DateOnly ReceivedOn, string? Notes, string Status, Guid? ReceiptId,
    string? ReceiptNumber, DateTime CreatedAtUtc);

public sealed record GetGoodsContributionsQuery(Guid ProgramId, Guid? SupplierId) : IQuery<IReadOnlyList<GoodsContributionDto>>;

/// <summary>SE-4: one month of a sponsor's statement. <see cref="Paid"/> = cash + counted goods; <see cref="Running"/> = the
/// running difference (paid − required) from the statement's first month.</summary>
public sealed record StatementMonth(DateOnly Month, decimal Required, decimal Cash, decimal Goods, decimal Paid, decimal Difference, decimal Running);

/// <summary>One payment on the statement: <see cref="Kind"/> Cash (an approved contribution) or Goods (a counted donation).</summary>
public sealed record StatementPayment(DateOnly Date, string Kind, string? Number, decimal Amount, string? Detail);

/// <summary>A family the commitment shares. With hidden names <see cref="Label"/> is «أسرة n» and the ids are null.
/// <see cref="Received"/> = what this sponsor was charged for the family in the range.</summary>
public sealed record StatementFamily(string Label, Guid? FamilyId, string? FamilyNumber, decimal Percent, bool IsActive, decimal Received);

public sealed record SponsorStatement(
    Guid ProgramId, string ProgramNumber, string ProgramNameAr, Guid CommitmentId, Guid SponsorSupplierId, string SponsorNameAr,
    string? SponsorPhone, string Kind, decimal MonthlyAmount, DateOnly StartMonth, DateOnly? EndMonth, string Status, bool IsEarmarked,
    DateOnly From, DateOnly To, bool NamesHidden, decimal TotalRequired, decimal TotalCash, decimal TotalGoods, decimal TotalPaid,
    decimal Remaining, decimal Balance, decimal Debt, IReadOnlyList<StatementMonth> Months, IReadOnlyList<StatementPayment> Payments,
    IReadOnlyList<StatementFamily> Families);

/// <summary>SE-4: <see cref="From"/>/<see cref="To"/> are months (any day of the month); default the last 6 months to this
/// month, at most 24. <see cref="HideNames"/> replaces family names by «أسرة n» (a statement handed to the sponsor).</summary>
public sealed record GetSponsorStatementQuery(Guid ProgramId, Guid CommitmentId, DateOnly? From, DateOnly? To, bool HideNames) : IQuery<SponsorStatement>;

/// <summary>SE-4: a sponsor's position for a reminder. Required/paid run from his start month (at most 24 months back) to the
/// end of <c>Month</c>; the web builds the WhatsApp link from <see cref="Phone"/>.</summary>
public sealed record SponsorReminder(
    Guid CommitmentId, Guid SponsorSupplierId, string SponsorNameAr, string? Phone, decimal ThisMonthRequired, decimal ThisMonthPaid,
    decimal RequiredToDate, decimal PaidToDate, decimal Remaining, int MonthsBehind);

public sealed record SponsorReminderList(Guid ProgramId, string ProgramNameAr, DateOnly Month, IReadOnlyList<SponsorReminder> Sponsors);

public sealed record GetSponsorRemindersQuery(Guid ProgramId, DateOnly? Month) : IQuery<SponsorReminderList>;

/// <summary>SE-4: one forecast month. <see cref="Committed"/> = what active commitments still owe that month;
/// <see cref="Gap"/> = committed − cash required (negative = short); <see cref="ProjectedPool"/> assumes every sponsor pays.</summary>
public sealed record ForecastMonth(
    DateOnly Month, decimal CashRequired, decimal GoodsValue, int Rows, decimal Committed, decimal Gap, decimal ProjectedPool);

public sealed record ProgramForecast(Guid ProgramId, DateOnly Today, decimal Pool, IReadOnlyList<ForecastMonth> Months);

public sealed record GetProgramForecastQuery(Guid ProgramId, int Months) : IQuery<ProgramForecast>;

/// <summary>SE-4: the program's dashboard. <see cref="EarmarkedHeld"/> = money sponsors paid that is still theirs;
/// <see cref="SponsorsOwe"/> = Σ behind sponsors' negative balances; <see cref="Next30"/> is the due list for the next 30 days.</summary>
public sealed record ProgramDashboard(
    Guid ProgramId, DateOnly Today, int ActiveEnrollments, int WaitingEnrollments, int PausedEnrollments, int ExitedEnrollments,
    int? TargetFamilies, int ActiveSponsors, decimal CommittedThisMonth, decimal CashThisMonth, decimal GoodsThisMonth,
    decimal CollectedThisMonth, decimal MoneyIn, decimal MoneyOut, decimal Pool, decimal EarmarkedHeld, decimal SponsorsOwe,
    decimal PendingGoodsValue, int PreparedOrders, int ApprovedOrders, int PendingDeliveries, int DeliveredThisMonth, int OverdueRows,
    DashboardDue Next30);

public sealed record DashboardDue(int Rows, int HeldRows, decimal CashRequired, decimal CashShortage, decimal GoodsValue);

public sealed record GetProgramDashboardQuery(Guid ProgramId) : IQuery<ProgramDashboard>;

/// <summary>SE-4: one event in a family's programs, newest first. <see cref="Kind"/>: Enrolled, Waitlisted, Exited,
/// EntryStarted, EntryEnded, Support (an order line; <see cref="State"/> = Pending / Delivered / NotReceived).</summary>
public sealed record FamilyTimelineEvent(
    DateOnly Date, string Kind, Guid ProgramId, string ProgramNumber, string ProgramNameAr, string? SupportKind, decimal? Amount,
    string? ItemNameAr, decimal? Quantity, decimal? Value, string? Reference, string? State, string? Note);

public sealed record GetFamilyProgramTimelineQuery(Guid FamilyId, Guid? ProgramId) : IQuery<IReadOnlyList<FamilyTimelineEvent>>;
