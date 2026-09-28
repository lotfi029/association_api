namespace Kitchen.Domain.Enums;

/// <summary>KS-A2 (P12): a plan built by hand, or the one-line plan behind a production request
/// («طلب سريع»).</summary>
internal enum PlanOrigin : byte
{
    Manual = 1,
    QuickRequest = 2,
}
