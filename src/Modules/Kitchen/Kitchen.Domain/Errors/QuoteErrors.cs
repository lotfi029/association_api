using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class QuoteErrors
{
    public static readonly Error NotFound = Error.NotFound("Quote.NotFound", "The donation quote was not found.");

    /// <summary>MC (§7): only a Draft is edited; sending needs a Draft; accepting or declining needs Draft or Sent.</summary>
    public static readonly Error NotEditable = Error.Conflict("Quote.NotEditable", "This quote can no longer be changed in this way.");

    public static readonly Error Expired = Error.Conflict("Quote.Expired", "This quote has expired.");

    /// <summary>MC (§7): accept needs a donor - an existing supplier, a new one, or the walk-in name on the quote.</summary>
    public static readonly Error DonorRequired = Error.BadRequest("Quote.DonorRequired", "Choose the donor, or enter the new donor's name, to accept the quote.");

    /// <summary>MC (§7): only on convert - an inactive meal can be quoted but not produced.</summary>
    public static readonly Error MealInactive = Error.Conflict("Quote.MealInactive", "The meal is inactive; it can be quoted but not produced.");

    /// <summary>MC (§7, SE E3): converting needs an active season on the chosen kitchen.</summary>
    public static readonly Error NoActiveSeason = Error.Conflict("Quote.NoActiveSeason", "The chosen kitchen has no active season.");

    public static readonly Error NotAccepted = Error.Conflict("Quote.NotAccepted", "Only an accepted quote can be converted.");

    /// <summary>FIX-2 (B9): the donor found (by phone, or chosen) is inactive - activate it or choose another.</summary>
    public static readonly Error DonorInactive = Error.Conflict("Quote.DonorInactive", "The donor is inactive; activate them or choose another donor.");

    /// <summary>FIX-2 (B10): a walk-in with no phone and no exact name match can't be told apart from a new donor.</summary>
    public static readonly Error DonorPhoneRequired = Error.BadRequest(
        "Quote.DonorPhoneRequired", "Enter the donor's phone, or choose an existing donor, to accept the quote.");

    /// <summary>FIX-2 (B11): accepting stamps the kitchen's active season - a kitchen is required.</summary>
    public static readonly Error KitchenRequired = Error.BadRequest("Quote.KitchenRequired", "Choose the kitchen before accepting the quote.");
}
