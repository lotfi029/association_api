namespace Finance.Domain.Enums;

/// <summary>Rev. 2 (D-R2-9): what a category is used for. 1/2/5 are system-only: refused on a manual document (409 <c>Finance.SystemCategory</c>).</summary>
internal enum CategoryKind : byte
{
    Normal = 0,
    LoanPayout = 1,
    LoanRepayment = 2,
    AssetPurchase = 3,
    Payroll = 4,
    Settlement = 5,
}
