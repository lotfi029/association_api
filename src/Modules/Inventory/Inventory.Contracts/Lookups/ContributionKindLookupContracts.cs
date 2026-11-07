namespace Inventory.Contracts.Lookups;

/// <summary>B1.2-1: a role-safe echo of <c>ContributionKindSummary</c> for a receipt-creation
/// screen that needs to name a kind (<c>Inventory.StockEntries.View</c> since INV2-S6) but should not need
/// <c>Settings.View</c> the way the admin CRUD list does. Reuses
/// <c>GetContributionKindsQuery</c>/<c>GetContributionKindsHandler</c> - no separate query or
/// handler exists for this narrower shape.</summary>
public sealed record ContributionKindLookupItem(Guid Id, string NameAr, bool IsActive);
