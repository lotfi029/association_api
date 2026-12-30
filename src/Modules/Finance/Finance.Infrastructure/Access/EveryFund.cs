using Finance.Contracts;

namespace Finance.Infrastructure.Access;

/// <summary>The funds of nobody: every one of them, for a read with no signed-in person whose answer says which fund each record is in
/// (what waits, for the notifications). Never for a request: a person's own funds are <see cref="FundContext"/>'s.</summary>
internal sealed class EveryFund : IFundContext
{
    public static readonly EveryFund Instance = new();

    private EveryFund()
    {
    }

    public IReadOnlyCollection<Guid> AccessibleFundIds => [];

    public bool HasAllFunds => true;

    public bool CanAccess(Guid fundId) => true;

    public bool CanSeeMoney(Guid fundId) => true;

    public bool CanTakeFromPockets => false;
}
