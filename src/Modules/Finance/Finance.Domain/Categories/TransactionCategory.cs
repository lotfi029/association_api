using Finance.Domain.Enums;
using Finance.Domain.Errors;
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
        string code, string nameAr, CategoryDirection direction, CategoryAppliesTo appliesTo, Guid? parentId, bool isSystem)
    {
        Code = code;
        NameAr = nameAr;
        Direction = direction;
        AppliesTo = appliesTo;
        ParentId = parentId;
        IsSystem = isSystem;
    }

    public string Code { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public CategoryDirection Direction { get; private set; }
    public CategoryAppliesTo AppliesTo { get; private set; }
    public Guid? ParentId { get; private set; }
    public bool IsSystem { get; private set; }

    /// <summary>Rev. 2 (D-R2-9): what the category is used for. Kinds 1/2/5 are system-only.</summary>
    public CategoryKind Kind { get; private set; }

    public static Result<TransactionCategory> Create(
        string code, string nameAr, CategoryDirection direction, CategoryAppliesTo appliesTo, Guid? parentId) =>
        New(code, nameAr, direction, appliesTo, parentId, isSystem: false);

    /// <summary>Seeding only (<c>FinanceSeeder</c>).</summary>
    public static Result<TransactionCategory> Seed(
        string code, string nameAr, CategoryDirection direction, CategoryAppliesTo appliesTo, bool isSystem,
        CategoryKind kind = CategoryKind.Normal)
    {
        Result<TransactionCategory> created = New(code, nameAr, direction, appliesTo, parentId: null, isSystem);
        if (created.IsFailure)
        {
            return created;
        }

        TransactionCategory category = created.Value!;
        category.Kind = kind;
        return category;
    }

    /// <summary>Rev. 2 seeding only: an existing user category with the exact name of a new system category (e.g.
    /// «الرواتب والأجور» created by hand) is adopted rather than duplicated - it takes the system code, kind and
    /// AppliesTo, becomes a system category and loses any parent (a system category has none).</summary>
    public Result AdoptAsSystem(string code, CategoryAppliesTo appliesTo, CategoryKind kind)
    {
        if (DomainErrors.Blank(code))
        {
            return DomainErrors.NumberRequired;
        }

        Code = code;
        AppliesTo = appliesTo;
        Kind = kind;
        ParentId = null;
        IsSystem = true;
        SetActive(true);

        return Result.Success();
    }

    /// <summary>Rev. 2 seeding only: sets the kind of an existing system category (idempotent).</summary>
    public void SetKind(CategoryKind kind) => Kind = kind;

    private static Result<TransactionCategory> New(
        string code, string nameAr, CategoryDirection direction, CategoryAppliesTo appliesTo, Guid? parentId, bool isSystem)
    {
        if (DomainErrors.Blank(code))
        {
            return DomainErrors.NumberRequired;
        }

        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        return new TransactionCategory(code, nameAr, direction, appliesTo, parentId, isSystem);
    }

    /// <summary>Names can change on any category. A system category keeps its <see cref="AppliesTo"/> and has no
    /// parent - the caller refuses a change to either (409).</summary>
    public Result Update(string nameAr, CategoryAppliesTo appliesTo, Guid? parentId)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        NameAr = nameAr;
        AppliesTo = appliesTo;
        ParentId = parentId;

        return Result.Success();
    }

    public Result Deactivate()
    {
        if (IsSystem)
        {
            return FinanceErrors.SystemCategory;
        }

        SetActive(false);

        return Result.Success();
    }

    public void Activate() => SetActive(true);

    /// <summary>The seeded system categories, by their immutable codes.</summary>
    public static class SystemCodes
    {
        /// <summary>«كفالات» - income, any fund (D-FIN-16).</summary>
        public const string Sponsorships = "SPONSOR";

        /// <summary>INT-1: «صرف كفالات» - expense, any fund: a sponsorship's executed cash order.</summary>
        public const string SponsorshipPayouts = "SPONSOR-OUT";

        /// <summary>«مشتريات المطبخ» - expense, any fund: a purchase of the kitchen (D-FIN-20).</summary>
        public const string KitchenPurchases = "KITCHEN-PURCH";

        /// <summary>«تكاليف تشغيل المطبخ» - expense, any fund: a production line's «تكاليف أخرى» (KOC).</summary>
        public const string KitchenOperating = "KITCHEN-OTHER";

        /// <summary>PO-6S: «مرتجع مشتريات» - income, any fund: a confirmed purchase return (the vendor owes its value).</summary>
        public const string PurchaseReturns = "PURCH-RETURN";

        /// <summary>«مشتريات المخزن» - expense, any fund: every other purchase (O5).</summary>
        public const string StorePurchases = "STORE-PURCH";

        /// <summary>«تسوية فرق» - the income side of a reconciliation adjustment.</summary>
        public const string ReconciliationGain = "RECON-IN";

        /// <summary>«تسوية فرق» - the expense side of a reconciliation adjustment.</summary>
        public const string ReconciliationLoss = "RECON-OUT";

        /// <summary>Rev. 2: «صرف قرض حسن» - expense, loan fund, Kind LoanPayout.</summary>
        public const string LoanPayout = "LOAN-PAYOUT";

        /// <summary>Rev. 2: «سداد قرض حسن» - income, loan fund, Kind LoanRepayment.</summary>
        public const string LoanRepayment = "LOAN-REPAY";

        /// <summary>Rev. 2: «تبرعات للقرض الحسن» - income, loan fund.</summary>
        public const string LoanDonations = "LOAN-DONATIONS";

        /// <summary>Rev. 2: «شراء أصل» - expense, any fund, Kind AssetPurchase.</summary>
        public const string AssetPurchase = "ASSET-PURCH";

        /// <summary>Rev. 2: «بيع أصول» - income, any fund.</summary>
        public const string AssetSale = "ASSET-SALE";

        /// <summary>Rev. 2: «الرواتب والأجور» - expense, any fund, Kind Payroll.</summary>
        public const string Payroll = "PAYROLL";

        /// <summary>Rev. 2: «حصة الجمعية في التأمينات» - expense, any fund, Kind Payroll.</summary>
        public const string PayrollInsurance = "PAYROLL-INS";

        /// <summary>Rev. 2: «سداد مستحقات» - expense, any fund, Kind Settlement.</summary>
        public const string SettlePay = "SETTLE-PAY";

        /// <summary>Rev. 2: «تحصيل مستحقات» - income, any fund, Kind Settlement.</summary>
        public const string SettleCollect = "SETTLE-COLLECT";

        /// <summary>Rev. 2: «إعفاءات وديون معدومة» - expense, any fund; used by entries only (E5).</summary>
        public const string WriteOff = "WRITE-OFF";

        /// <summary>NWF N3 (03-schema): «مساعدات احتياجات الأسر» - expense, any fund: the need form's default category for a
        /// money need. A Normal category, not reserved: a person may pick it by hand too.</summary>
        public const string NeedAid = "NEED-AID";
    }
}
