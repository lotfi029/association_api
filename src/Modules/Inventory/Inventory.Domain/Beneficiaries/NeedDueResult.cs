namespace Inventory.Domain.Beneficiaries;

/// <summary><see cref="NeedDueEvaluator"/>'s own result for one Need at one evaluation instant.
/// <see cref="Remaining"/> is a quantity, not a boolean (FR-DST-007 permits several distributions
/// per period) - <c>Remaining &gt; 0</c> is what "due" means to a caller.</summary>
internal sealed record NeedDueResult(DateOnly PeriodStart, DateOnly? PeriodEnd, decimal Entitlement, decimal Issued, decimal Remaining);
