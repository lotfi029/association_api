using Beneficiaries.Domain.Errors;
using SharedKernel;

namespace Beneficiaries.Domain.Needs;

/// <summary>NWF (03 <c>CK_Needs_Kind_Shape</c>): what a need of each kind must carry - the same rule the database checks,
/// returned as a <see cref="Result"/> so a missed validator is a 400, never a 500. Readiness is separate
/// (<see cref="NeedReadiness"/>).</summary>
internal static class NeedShape
{
    /// <summary>03: <c>numeric(18,3)</c> and <c>numeric(12,2)</c>.</summary>
    public const decimal QuantityMax = 999_999_999_999_999.999m;
    public const decimal AmountMax = 9_999_999_999.99m;

    public static Result Check(NeedFields f)
    {
        if (f.CategoryId == Guid.Empty || !Enum.IsDefined(f.Kind) || !Enum.IsDefined(f.Priority))
        {
            return DomainErrors.ValueOutOfRange;
        }

        Result kind = f.Kind == NeedKind.Finance ? CheckMoney(f.Money) : CheckStock(f.Stock, f.Kind == NeedKind.Lending);
        if (kind.IsFailure)
        {
            return kind;
        }

        return TooLong(f.Description, Need.DescriptionMax) || TooLong(f.Notes, Need.NotesMax)
            ? DomainErrors.ValueOutOfRange
            : Result.Success();
    }

    private static Result CheckStock(NeedStockFields? stock, bool lending)
    {
        if (stock is null || stock.ItemId == Guid.Empty)
        {
            return NeedErrors.ItemRequired;
        }

        // 03: Issue > 0 in the stock unit (whole when the unit allows no fractions); Lending a whole number ≥ 1 (devices).
        bool whole = lending || stock.WholeOnly;
        if (stock.Quantity <= 0 || stock.Quantity > QuantityMax || whole && stock.Quantity != decimal.Truncate(stock.Quantity)
            || stock.Quantity.Scale > 3 && stock.Quantity != decimal.Round(stock.Quantity, 3))
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (!Enum.IsDefined(stock.Period) || stock.WarehouseId == Guid.Empty)
        {
            return DomainErrors.ValueOutOfRange;
        }

        NeedReceiver? r = lending ? stock.Receiver : null;
        return TooLong(r?.Name, Need.ReceiverNameMax) || TooLong(r?.NationalId, Need.ReceiverNationalIdMax) || TooLong(r?.Phone, Need.ReceiverPhoneMax)
            ? DomainErrors.ValueOutOfRange
            : Result.Success();
    }

    private static Result CheckMoney(NeedMoneyFields? money)
    {
        if (money is null)
        {
            return NeedErrors.AmountRequired;
        }

        if (money.Amount <= 0 || money.Amount > AmountMax || money.Amount != decimal.Round(money.Amount, 2))
        {
            return DomainErrors.ValueOutOfRange;
        }

        return money.AccountId == Guid.Empty || money.ExpenseCategoryId == Guid.Empty || money.AccountId is not null && money.FundId is null
            ? DomainErrors.ValueOutOfRange
            : Result.Success();
    }

    private static bool TooLong(string? s, int max) => s is not null && s.Trim().Length > max;
}

/// <summary>NWF (03 <c>CompletedByDocType</c>): which document may finish which kind of need.</summary>
internal static class NeedDocTypeRules
{
    public const string StockIssue = "StockIssue";
    public const string Lending = "Lending";
    public const string Expense = "Expense";

    public static bool Fits(NeedKind kind, string docType) => kind switch
    {
        NeedKind.Issue => docType == StockIssue,
        NeedKind.Lending => docType == Lending,
        NeedKind.Finance => docType == Expense,
        _ => false,
    };
}

/// <summary>NWF (01 "What a need must hold", D23/D24): the fields «تنفيذ» needs that are empty - their Arabic names, in the
/// order the need window shows them. Empty list = ready. The tag «بيانات ناقصة» and the disabled «تنفيذ» reason read this.</summary>
internal static class NeedReadiness
{
    public const string WarehouseAr = "المخزن";
    public const string ReceiverAr = "اسم المستلم";
    public const string AccountAr = "الحساب";
    public const string ExpenseCategoryAr = "بند المصروف";

    /// <summary>The tag «بيانات ناقصة»: a Draft need with a missing field (a final need is past readiness).</summary>
    public static bool Incomplete(bool draft, IReadOnlyList<string> missing) => draft && missing.Count > 0;

    public static IReadOnlyList<string> Missing(Need need) =>
        Missing(need.Kind, need.WarehouseId, need.ReceiverName, need.AccountId, need.ExpenseCategoryId);

    public static IReadOnlyList<string> Missing(NeedKind kind, Guid? warehouseId, string? receiverName, Guid? accountId, Guid? expenseCategoryId)
    {
        List<string> missing = [];
        if (kind is NeedKind.Issue or NeedKind.Lending && warehouseId is null)
        {
            missing.Add(WarehouseAr);
        }

        if (kind == NeedKind.Lending && string.IsNullOrWhiteSpace(receiverName))
        {
            missing.Add(ReceiverAr);
        }

        if (kind == NeedKind.Finance && accountId is null)
        {
            missing.Add(AccountAr);
        }

        if (kind == NeedKind.Finance && expenseCategoryId is null)
        {
            missing.Add(ExpenseCategoryAr);
        }

        return missing;
    }
}
