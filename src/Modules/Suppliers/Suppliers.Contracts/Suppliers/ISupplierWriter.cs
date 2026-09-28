namespace Suppliers.Contracts;

/// <summary>
/// MC-A2 (§4.3, C4/C7): the one minimal write another module may make into Suppliers - a walk-in donor accepted
/// on a kitchen donation quote. <see cref="CreateDonorAsync"/> first looks for an existing supplier with the same
/// phone (digits compared) and returns it; otherwise it creates a donor of <paramref name="supplierType"/>
/// (DonorIndividual or DonorOrganisation). Idempotent by phone. It commits in the Suppliers module's own
/// transaction - a caller in another module cannot enlist it in its own (see the caller's note).
/// </summary>
public interface ISupplierWriter
{
    Task<DonorWriteResult> CreateDonorAsync(string nameAr, string? phone, string supplierType, CancellationToken ct = default);
}

/// <summary><see cref="Created"/> false = an existing supplier was matched by phone.</summary>
public sealed record DonorWriteResult(Guid SupplierId, bool Created);
