using Kitchen.Contracts.Requests;

namespace Kitchen.Contracts;

/// <summary>
/// A read-only, batch-shaped view of material requests for Inventory's own K5 handlers -
/// checking a request belongs to a given kitchen and is Submitted/PartiallyIssued before issuing
/// against it, and Inventory's own "open kitchen requests" list. Mirrors
/// <c>Beneficiaries.Contracts.IBeneficiaryNeedReader</c>'s own shape exactly. Implemented
/// <c>internal</c> in <c>Kitchen.Infrastructure</c>, queried <c>AsNoTracking</c>.
/// <see cref="MaterialRequestSnapshot.Status"/> is a string, matching every other cross-module
/// snapshot's own convention (Inventory parses it with <c>EnumInput.TryParseDefined</c>; a parse
/// failure means the contract has drifted, not a user error).
/// </summary>
public interface IKitchenRequestReader
{
    Task<IReadOnlyList<MaterialRequestSnapshot>> GetAsync(IReadOnlyCollection<Guid> requestIds, CancellationToken ct = default);

    /// <summary>Open means Submitted or PartiallyIssued (K4's plan §2 own definition) - the set an
    /// Inventory Storekeeper/InventoryManager picks a request to issue against from.</summary>
    Task<MaterialRequestPage> GetOpenPageAsync(Guid? kitchenId, int page, int pageSize, CancellationToken ct = default);

    /// <summary>FIX-3 (C10): the number of open requests per kitchen, in one query (a kitchen with none is absent).</summary>
    Task<IReadOnlyDictionary<Guid, int>> CountOpenAsync(IReadOnlyCollection<Guid> kitchenIds, CancellationToken ct = default);
}

public sealed record MaterialRequestLineSnapshot(Guid Id, Guid ProductId, decimal RequestedQty, decimal IssuedQty);

/// <summary>KXF-4 (N2): <see cref="Purpose"/> and <see cref="Extra"/> are set only on an extra's request (null otherwise).</summary>
public sealed record MaterialRequestSnapshot(
    Guid Id, string Number, Guid KitchenId, DateOnly NeededBy, string Status, IReadOnlyList<MaterialRequestLineSnapshot> Lines,
    string? Purpose = null, MaterialRequestExtraInfo? Extra = null);

public sealed record MaterialRequestPage(IReadOnlyList<MaterialRequestSnapshot> Items, int TotalCount);
