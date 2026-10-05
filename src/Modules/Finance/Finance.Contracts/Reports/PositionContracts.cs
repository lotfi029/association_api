using BuildingBlocks.Messaging;

namespace Finance.Contracts.Reports;

/// <summary>Rev. 2 §3.7 «ما نملكه وما علينا»: one fund's position as of a date. Net = cash + loans + assets + owed to us −
/// we owe.</summary>
public sealed record PositionFundRow(
    Guid FundId, string FundNameAr, string FundKind, decimal Cash, decimal Loans, decimal Assets, decimal OwedToUs, decimal WeOwe, decimal Net);

public sealed record PositionReport(
    DateOnly AsOf, IReadOnlyList<PositionFundRow> Funds, decimal Cash, decimal Loans, decimal Assets, decimal OwedToUs, decimal WeOwe, decimal Net);

/// <summary>Default <see cref="AsOf"/> = today (Cairo).</summary>
public sealed record GetPositionQuery(DateOnly? AsOf) : IQuery<PositionReport>;
