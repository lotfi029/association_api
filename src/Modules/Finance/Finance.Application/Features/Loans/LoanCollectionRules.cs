namespace Finance.Application.Features.Loans;

/// <summary>Rev. 2 §3.2 / SR-5.11: the collection checks shared by the preview, the create and the review.</summary>
internal static class LoanCollectionRules
{
    /// <summary>D-R2-13: the review reason of a collection that differs from the installment by more than 0.50 - the
    /// sheet's «المبلغ يختلف عن القسط». The review endpoint clears only this reason.</summary>
    public const string ReviewReason = "المبلغ يختلف عن القسط";
}
