namespace Finance.Domain.Assets;

/// <summary>One month of depreciation a run would write.</summary>
internal readonly record struct DepreciationMonth(int Year, int Month, decimal Amount, decimal AccumulatedAfter);

/// <summary>
/// Rev. 2 §3.5: the pure monthly-depreciation rule, the one place it is computed.
/// <list type="bullet">
/// <item>months run from the month after <see cref="FixedAsset.AcquiredOn"/>; the n-th month after acquisition is month n;</item>
/// <item>each month = <see cref="FixedAsset.Monthly"/> (ROUND(cost ÷ (life × 12), 2)), never more than what is left of
/// <see cref="FixedAsset.Depreciable"/> (cost − opening depreciation, D-9);</item>
/// <item>month life × 12 takes everything that is left, so the total ends at exactly <see cref="FixedAsset.Depreciable"/>
/// whichever way the rounding went;</item>
/// <item>a disposed asset gets no month after its disposal month; a fully depreciated one gets none at all.</item>
/// </list>
/// </summary>
internal static class AssetDepreciationCalculator
{
    public static int Index(int year, int month) => year * 12 + month - 1;

    public static (int Year, int Month) FromIndex(int index) => (index / 12, index % 12 + 1);

    /// <param name="asset">The asset (LifeYears 0 → nothing).</param>
    /// <param name="last">The asset's latest existing row (year, month, accumulated after), or null.</param>
    /// <param name="year">The requested month's year - the run writes every missing month up to it.</param>
    /// <param name="month">The requested month.</param>
    public static IReadOnlyList<DepreciationMonth> MissingMonths(FixedAsset asset, (int Year, int Month, decimal AccumulatedAfter)? last, int year, int month)
    {
        var rows = new List<DepreciationMonth>();
        if (asset.LifeYears == 0 || !asset.IsActive)
        {
            return rows;
        }

        int acquired = Index(asset.AcquiredOn.Year, asset.AcquiredOn.Month);
        int first = acquired + 1;
        int lastLifeMonth = acquired + asset.LifeYears * 12;
        int end = Index(year, month);
        if (asset.DisposedOn is DateOnly disposed)
        {
            end = Math.Min(end, Index(disposed.Year, disposed.Month));
        }

        end = Math.Min(end, lastLifeMonth);
        decimal accumulated = last?.AccumulatedAfter ?? 0m;
        int start = last is { } l ? Math.Max(first, Index(l.Year, l.Month) + 1) : first;
        for (int i = start; i <= end; i++)
        {
            decimal left = asset.Depreciable - accumulated;
            if (left <= 0)
            {
                break;
            }

            decimal amount = i == lastLifeMonth ? left : Math.Min(asset.Monthly, left);
            accumulated += amount;
            (int y, int m) = FromIndex(i);
            rows.Add(new DepreciationMonth(y, m, amount, accumulated));
        }

        return rows;
    }
}
