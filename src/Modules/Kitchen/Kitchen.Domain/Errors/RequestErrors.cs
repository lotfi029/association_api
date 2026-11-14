using SharedKernel;

namespace Kitchen.Domain.Errors;

internal static class RequestErrors
{
    /// <summary>RV4 (KIT-L4): one line per product on a request.</summary>
    public static readonly Error DuplicateProduct = Error.Conflict(
        "Request.DuplicateProduct", "This product is already on the request; remove its line and add it again with the new quantity.");

    public static readonly Error NotFound = Error.NotFound("Request.NotFound", "Material request was not found.");

    public static readonly Error LineNotFound =
        Error.NotFound("Request.LineNotFound", "Material request line was not found.");

    public static readonly Error NotDraft =
        Error.Conflict("Request.NotDraft", "This action is only allowed while the request is Draft.");

    public static readonly Error NoItems =
        Error.Conflict("Request.NoItems", "A material request must have at least one line before it can be submitted.");

    public static readonly Error NotSubmitted =
        Error.Conflict("Request.NotSubmitted", "This action is only allowed while the request is Submitted.");

    public static readonly Error NotPartiallyIssued =
        Error.Conflict("Request.NotPartiallyIssued", "A request can only be closed while it is PartiallyIssued.");

    public static readonly Error ProductNotFound =
        Error.NotFound("Request.ProductNotFound", "Product was not found.");

    public static readonly Error QuantityMustBeInteger =
        Error.BadRequest("Request.QuantityMustBeInteger", "This product's unit does not allow fractional quantities.");

    public static readonly Error QuantityMustBePositive = Error.BadRequest("Request.QuantityMustBePositive", "The requested quantity must be above zero.");
}
