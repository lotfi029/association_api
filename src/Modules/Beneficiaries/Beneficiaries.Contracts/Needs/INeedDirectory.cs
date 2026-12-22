namespace Beneficiaries.Contracts.Needs;

/// <summary>NWF (04 "Contracts"): a need as a writer in another module sees it. <see cref="Amount"/> is the need's own amount
/// (the writer applies its own money rules); <see cref="Missing"/> the Arabic names of the empty document fields.</summary>
public sealed record NeedRef(
    Guid Id, string Number, Guid FamilyId, Guid? BeneficiaryId, string Kind, string Status, Guid CategoryId, Guid? ItemId,
    decimal? Quantity, Guid? WarehouseId, string? ReceiverName, string? ReceiverNationalId, string? ReceiverPhone, string? PeriodType,
    decimal? Amount, Guid? AccountId, Guid? FundId, Guid? ExpenseCategoryId, string? Description, bool FamilyActive,
    IReadOnlyList<string> Missing)
{
    /// <summary>The names in <see cref="Missing"/> a press's own choice can fill (NeedReadiness in the domain writes them).</summary>
    public const string WarehouseAr = "المخزن";
    public const string AccountAr = "الحساب";

    /// <summary>The need as if it held this warehouse: the choice is the press's, the need itself does not change.</summary>
    public NeedRef WithWarehouse(Guid warehouseId) =>
        this with { WarehouseId = warehouseId, Missing = [.. Missing.Where(m => m != WarehouseAr)] };

    /// <summary>The need as if it held this account (see <see cref="WithWarehouse"/>).</summary>
    public NeedRef WithAccount(Guid accountId) =>
        this with { AccountId = accountId, Missing = [.. Missing.Where(m => m != AccountAr)] };
}

/// <summary>NWF: read needs by id for a writer in another module (Inventory, Finance), set-based, AsNoTracking, org-wide.
/// A need under a sensitive root is returned only when <paramref name="includeSensitive"/> is true (the caller holds
/// Members.Health); otherwise it is absent - "not found", never "forbidden", so its existence is not revealed.</summary>
public interface INeedDirectory
{
    Task<IReadOnlyList<NeedRef>> GetAsync(IReadOnlyCollection<Guid> needIds, bool includeSensitive, CancellationToken ct = default);
}

/// <summary>NWF: one module's documents that point at a need. <see cref="Numbers"/> = every document in any status (a delete
/// is refused while any exists - D13); <see cref="DraftNumbers"/> = the Draft ones waiting to be finished (D24: the need
/// can't be edited, cancelled or moved while one exists).</summary>
public sealed record NeedUsage(Guid NeedId, string KindAr, IReadOnlyList<string> Numbers, IReadOnlyList<string> DraftNumbers);

/// <summary>NWF: implemented by every module that stores a need id (Inventory: issue lines, lendings, PO need rows; Finance:
/// transaction needs). Batched: one call for many needs; only needs with at least one document are returned. Replaces the
/// line-era <c>INeedLineUsageProbe</c>. <b>A new column holding a need id needs a probe</b>, or deleting the need strands it.</summary>
public interface INeedUsageProbe
{
    Task<IReadOnlyList<NeedUsage>> GetAsync(IReadOnlyCollection<Guid> needIds, CancellationToken ct = default);
}
