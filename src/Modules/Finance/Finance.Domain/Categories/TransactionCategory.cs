using Finance.Domain.Enums;
using SharedKernel;

namespace Finance.Domain.Categories;

/// <summary>
/// Plan §1, table 4 - «بنود الإيرادات والمصروفات». One level of nesting (<see cref="ParentId"/> must be a top-level
/// category, checked by the caller). <see cref="Code"/> is immutable: the system categories are found by it
/// (<see cref="SystemCodes"/>), never by their Arabic name.
/// </summary>
internal sealed class TransactionCategory : Entity, IAuditable
{
    private TransactionCategory()
    {
    }

    private TransactionCategory(
        string code, string nameAr, string? nameEn, CategoryDirection direction, CategoryAppliesTo appliesTo, Guid? parentId, bool isSystem)
    {
        Code = code;
        NameAr = nameAr;
        NameEn = nameEn;
        Direction = direction;
        AppliesTo = appliesTo;
        ParentId = parentId;
        IsSystem = isSystem;
    }

    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public string? NameEn { get; private set; }
    public CategoryDirection Direction { get; private set; }
    public CategoryAppliesTo AppliesTo { get; private set; }
    public Guid? ParentId { get; private set; }
    public bool IsSystem { get; private set; }

    public static TransactionCategory Create(
        string code, string nameAr, string? nameEn, CategoryDirection direction, CategoryAppliesTo appliesTo, Guid? parentId) =>
        New(code, nameAr, nameEn, direction, appliesTo, parentId, isSystem: false);

    /// <summary>Seeding only (<c>FinanceSeeder</c>).</summary>
    public static TransactionCategory Seed(
        string code, string nameAr, string? nameEn, CategoryDirection direction, CategoryAppliesTo appliesTo, bool isSystem) =>
        New(code, nameAr, nameEn, direction, appliesTo, parentId: null, isSystem);

    private static TransactionCategory New(
        string code, string nameAr, string? nameEn, CategoryDirection direction, CategoryAppliesTo appliesTo, Guid? parentId, bool isSystem)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        return new TransactionCategory(code, nameAr, nameEn, direction, appliesTo, parentId, isSystem);
    }

    /// <summary>Names can change on any category. A system category keeps its <see cref="AppliesTo"/> and has no
    /// parent - the caller refuses a change to either (409).</summary>
    public void Update(string nameAr, string? nameEn, CategoryAppliesTo appliesTo, Guid? parentId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr;
        NameEn = nameEn;
        AppliesTo = appliesTo;
        ParentId = parentId;
    }

    public void Deactivate()
    {
        if (IsSystem)
        {
            throw new InvalidOperationException("A system category cannot be deactivated.");
        }

        SetActive(false);
    }

    public void Activate() => SetActive(true);

    /// <summary>The seeded system categories, by their immutable codes.</summary>
    public static class SystemCodes
    {
        /// <summary>«كفالات» - income, any fund (D-FIN-16).</summary>
        public const string Sponsorships = "SPONSOR";

        /// <summary>«مشتريات المطبخ» - expense, Kitchen fund (D-FIN-20).</summary>
        public const string KitchenPurchases = "KITCHEN-PURCH";

        /// <summary>«مشتريات المخزن» - expense, General fund (O5).</summary>
        public const string StorePurchases = "STORE-PURCH";

        /// <summary>«فروق تسوية» - the income side of a reconciliation adjustment.</summary>
        public const string ReconciliationGain = "RECON-IN";

        /// <summary>«فروق تسوية» - the expense side of a reconciliation adjustment.</summary>
        public const string ReconciliationLoss = "RECON-OUT";
    }
}
