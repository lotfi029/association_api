using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Meals;

/// <summary>KFIX-1/F2. Read-only - exposes K7's own <c>MealBatch</c> ("meals on hand") for the
/// first time; nothing before this session could list or read one.</summary>
public sealed record MealBatchSummary(
    Guid Id, Guid KitchenId, Guid MealId, Guid ProductionOrderId, DateTime ProducedAtUtc, DateTime UseByUtc,
    decimal ProducedQty, decimal RemainingQty, decimal? UnitCost, bool IsPartiallyValued, bool IsExpired,
    Guid? SponsorSupplierId = null, string? SponsorNameAr = null);

/// <summary><paramref name="OnlyAvailable"/> defaults to <see langword="true"/> at the call site
/// (the route's own query-parameter default) - <c>RemainingQty &gt; 0 AND UseByUtc &gt; now</c>.</summary>
public sealed record GetMealBatchesQuery(Guid? KitchenId, Guid? MealId, bool OnlyAvailable, int Page, int PageSize) : IQuery<MealBatchPage>;

/// <summary>KFIX-1b. Paging added after F2's first cut shipped unpaged - every other Kitchen list
/// query already takes <c>Page</c>/<c>PageSize</c> (<see cref="BuildingBlocks.Validation.PagingRules"/>).</summary>
public sealed record MealBatchPage(IReadOnlyList<MealBatchSummary> Items, int TotalCount);

public sealed record GetMealBatchQuery(Guid Id) : IQuery<MealBatchSummary>;
