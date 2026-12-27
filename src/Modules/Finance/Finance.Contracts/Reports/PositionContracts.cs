using BuildingBlocks.Messaging;

namespace Finance.Contracts.Reports;

/// <summary>Rev. 2 §3.7 «ما نملكه وما علينا»: one fund's position as of a date. Net = cash + loans + owed to us − we
/// owe (RAP 2026-12: the assets figure left with fixed assets). R2-FIX-1 (B2): <see cref="OpeningLoans"/> «قروض قائمة عند البدء» is the part of <see cref="Loans"/> that the
/// opening loans owed at go-live (an opening source of the fund, no cash out) - shown on its own, already inside Loans and
/// Net.</summary>
public sealed record PositionFundRow(
    Guid FundId, string FundNameAr, string FundKind, decimal Cash, decimal Loans, decimal OwedToUs, decimal WeOwe, decimal Net,
    decimal OpeningLoans = 0, Guid? ParentFundId = null);

public sealed record PositionReport(
    DateOnly AsOf, IReadOnlyList<PositionFundRow> Funds, decimal Cash, decimal Loans, decimal OwedToUs, decimal WeOwe, decimal Net,
    decimal OpeningLoans = 0);

/// <summary>Default <see cref="AsOf"/> = today (Cairo).</summary>
public sealed record GetPositionQuery(DateOnly? AsOf) : IQuery<PositionReport>;
