namespace Finance.Contracts.Transactions;

/// <summary>
/// What the user accepted when a posting answered 409 <c>Finance.FundShort</c>. <see cref="Missing"/> is the figure they saw: the
/// server works it out again under the locks, takes only what is really missing, and asks again when it grew.
/// With <see cref="FromGeneral"/> the rest comes from «صندوق الخير العام» (<see cref="GeneralBelowZero"/>: even if that takes it below
/// zero); without it the document's own fund goes below zero.
/// </summary>
public sealed record FundConsent(decimal Missing, bool FromGeneral, bool GeneralBelowZero = false);

/// <summary>What is left of one <see cref="FundConsent"/>: a press that posts several documents spends it one by one.</summary>
public sealed class FundConsentBudget(FundConsent? consent)
{
    public decimal Left { get; private set; } = consent?.Missing ?? 0m;

    public bool FromGeneral => consent is { FromGeneral: true };

    public bool GeneralBelowZero => consent is { FromGeneral: true, GeneralBelowZero: true };

    /// <summary>False without a consent, and when more is missing now than the user saw.</summary>
    public bool Covers(decimal missing) => consent is not null && missing <= Left;

    public void Spend(decimal missing) => Left -= missing;

    /// <summary>A document that spent it was rolled back.</summary>
    public void RestoreTo(decimal left) => Left = left;
}

/// <summary>Why a short fund can't take its rest from the general fund, in the 409's <c>reason</c>.</summary>
public static class FundShortReasons
{
    /// <summary>The caller's funds don't include the general one.</summary>
    public const string NoAccess = "NoAccess";

    /// <summary>The general fund doesn't have it either.</summary>
    public const string GeneralShort = "GeneralShort";

    /// <summary>The short fund IS the general one.</summary>
    public const string IsGeneral = "IsGeneral";

    /// <summary>Not a payment: only a payment is completed.</summary>
    public const string NotPayment = "NotPayment";
}
