using BuildingBlocks.Messaging;

namespace Suppliers.Contracts;

/// <summary>PNK D13: the places a supplier's type matters. Each one is a rule naming the types it allows
/// (<c>/api/suppliers/type-rules</c>). The codes never change; the Arabic names are what the screens show.</summary>
public static class SupplierFeatures
{
    /// <summary>The supplier of a purchase order (and of a purchase receipt).</summary>
    public const string PurchaseOrderSupplier = "PurchaseOrderSupplier";

    /// <summary>The sponsor of a production line.</summary>
    public const string LineSponsor = "LineSponsor";

    /// <summary>A sponsor who receives ready meals.</summary>
    public const string MealRecipient = "MealRecipient";

    /// <summary>A member of a sponsorship, or a sponsor who receives a sponsorship need (and a goods donation).</summary>
    public const string Sponsorship = "Sponsorship";

    public static readonly IReadOnlyList<string> All = [PurchaseOrderSupplier, LineSponsor, MealRecipient, Sponsorship];

    public static readonly IReadOnlyDictionary<string, string> NamesAr = new Dictionary<string, string>
    {
        [PurchaseOrderSupplier] = "مورد أمر الشراء",
        [LineSponsor] = "كفيل بند الإنتاج",
        [MealRecipient] = "مستلم الوجبات",
        [Sponsorship] = "الكفالات",
    };

    public static string NameAr(string feature) => NamesAr.TryGetValue(feature, out string? name) ? name : feature;

    public static bool IsKnown(string? feature) => feature is not null && NamesAr.ContainsKey(feature);
}

public sealed record SupplierTypeItem(Guid Id, string Code, string NameAr, int SortOrder, bool IsActive, int SupplierCount, IReadOnlyList<string> AllowedFor);

public sealed record GetSupplierTypesQuery(bool IncludeInactive) : IQuery<IReadOnlyList<SupplierTypeItem>>;

public sealed record CreateSupplierTypeCommand(string NameAr, int? SortOrder) : ICommand<Guid>;

public sealed record UpdateSupplierTypeCommand(Guid Id, string NameAr, int SortOrder) : ICommand;

public sealed record SetSupplierTypeActiveCommand(Guid Id, bool IsActive) : ICommand;

public sealed record SupplierTypeOrder(Guid Id, int SortOrder);

public sealed record ReorderSupplierTypesCommand(IReadOnlyList<SupplierTypeOrder> Items) : ICommand;

public sealed record SupplierTypeRuleItem(string Feature, string NameAr, IReadOnlyList<Guid> SupplierTypeIds);

public sealed record GetSupplierTypeRulesQuery : IQuery<IReadOnlyList<SupplierTypeRuleItem>>;

public sealed record SetSupplierTypeRuleCommand(string Feature, IReadOnlyList<Guid> SupplierTypeIds) : ICommand;
