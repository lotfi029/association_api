namespace Kitchen.Domain.Enums;

/// <summary>SE-A2 (F1): why a request exists. Initial = a release's "from the store now" part; TopUp = the
/// purchased quantities once a purchase order is fully received (or the manual fallback); ReRequest = a
/// re-request after rejection / stranded orders; Manual = a request a user builds by hand.</summary>
internal enum MaterialRequestPurpose : byte
{
    Manual = 1,
    Initial = 2,
    TopUp = 3,
    ReRequest = 4,

    /// <summary>KX (FR-017.8): the store part of one approved extra - one request per extra (and one more per
    /// purchase order it receives); <c>MaterialRequest.SourceExtraId</c> names it. Outside the plan index.</summary>
    Extra = 5,
}
