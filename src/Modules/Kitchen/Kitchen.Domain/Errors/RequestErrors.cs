using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class RequestErrors
{

    public static readonly Error NotFound = Error.NotFound("Request.NotFound", "Material request was not found.");

    public static readonly Error NotDraft =
        Error.Conflict("Request.NotDraft", "This action is only allowed while the request is Draft.");

    public static readonly Error NotSubmitted =
        Error.Conflict("Request.NotSubmitted", "This action is only allowed while the request is Submitted.");

    public static readonly Error PurchaseLive = Error.Conflict("Request.PurchaseLive", "The request's purchase order was already sent; it can't be cancelled.");
    public static readonly Error QuantityMustBePositive = Error.BadRequest("Request.QuantityMustBePositive", "The requested quantity must be above zero.");
}
