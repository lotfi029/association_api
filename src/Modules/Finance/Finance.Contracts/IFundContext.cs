namespace Finance.Contracts;

/// <summary>
/// D-FIN-19: the signed-in employee's fund scope, the Finance analogue of Inventory's warehouse scope.
/// Implemented as <c>FundContext</c> in <c>Finance.Infrastructure</c>, registered scoped (per request) - it reads
/// <c>fin.FundAccess</c> for the caller once per request, synchronously, and caches it.
/// </summary>
public interface IFundContext
{
    /// <summary>Funds this employee has a <c>fin.FundAccess</c> row for, with the pockets inside them. Empty for an employee with none.</summary>
    IReadOnlyCollection<Guid> AccessibleFundIds { get; }

    /// <summary>True when the caller holds <c>Finance.Funds.AllFunds</c> - every fund, no access rows needed.</summary>
    bool HasAllFunds { get; }

    /// <summary>True when <paramref name="fundId"/> is in scope (all funds, or an access row).</summary>
    bool CanAccess(Guid fundId);

    /// <summary>The one decision about who sees a fund's money: <c>Finance.Transactions.View</c>, and the fund in scope.</summary>
    bool CanSeeMoney(Guid fundId);

    /// <summary>Money leaves a program's pocket by hand (a payment, a transfer, the closing of the program) only with
    /// <c>Finance.Funds.AllowNegative</c>.</summary>
    bool CanTakeFromPockets { get; }
}
