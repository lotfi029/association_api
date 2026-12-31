namespace Beneficiaries.Domain.Needs;

/// <summary>Whose turn a need is, for one caller: «ما يمكنني تنفيذه الآن», «يحتاج خطوة مني», «بانتظار غيري», «منتهية».</summary>
internal enum NeedTurn
{
    Now,
    Step,
    Other,
    Done,
}

/// <summary>Whom a need of <see cref="NeedTurn.Other"/> waits for.</summary>
internal enum NeedWaitsFor
{
    Stock,
    Finance,
    Data,
}

/// <summary>What the caller may do with needs, from their permissions.</summary>
internal sealed record NeedCaller(bool Issues, bool Lends, bool Spends, bool Buys, bool Updates, bool FinishesIssues, bool FinishesExpenses)
{
    /// <summary>Who may do everything: for them <see cref="NeedTurn.Now"/> is every ready need, whoever is to act on it.</summary>
    public static readonly NeedCaller Everyone = new(true, true, true, true, true, true, true);
}

/// <summary>The live state of a need, from the stock and the documents made from it.</summary>
internal sealed record NeedSupplyState(bool Available, bool AwaitingCompletion);

internal static class NeedTurns
{
    /// <summary>A missing warehouse never blocks (the confirmation chooses it), nor does a missing account for who spends: it
    /// is Finance's to choose, so to everyone else the need waits for Finance.</summary>
    public static (NeedTurn Turn, NeedWaitsFor? WaitsFor) Of(Need need, NeedSupplyState state, NeedCaller caller)
    {
        if (!need.IsDraft)
        {
            return (NeedTurn.Done, null);
        }

        bool money = need.Kind == NeedKind.Finance;
        NeedWaitsFor owner = money ? NeedWaitsFor.Finance : NeedWaitsFor.Stock;
        if (state.AwaitingCompletion)
        {
            bool finishes = money ? caller.FinishesExpenses : need.Kind == NeedKind.Lending ? caller.Lends : caller.FinishesIssues;
            return Mine(finishes, NeedTurn.Step, owner);
        }

        if (NeedReadiness.Missing(need).Any(m => m is not (NeedReadiness.WarehouseAr or NeedReadiness.AccountAr)))
        {
            return Mine(caller.Updates, NeedTurn.Step, NeedWaitsFor.Data);
        }

        if (money || state.Available)
        {
            bool presses = money ? caller.Spends : need.Kind == NeedKind.Lending ? caller.Lends : caller.Issues;
            return Mine(presses, NeedTurn.Now, owner);
        }

        // Short of stock: buy it, or follow the open order.
        return Mine(caller.Buys, NeedTurn.Step, owner);
    }

    private static (NeedTurn, NeedWaitsFor?) Mine(bool mine, NeedTurn turn, NeedWaitsFor owner) => mine ? (turn, null) : (NeedTurn.Other, owner);
}
