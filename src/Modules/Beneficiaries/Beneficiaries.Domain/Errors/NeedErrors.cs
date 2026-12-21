using SharedKernel;

namespace Beneficiaries.Domain.Errors;

/// <summary>NWF (04-api.md "Error codes"): the need errors. Each code is a resx key (ar + en); the English text here is the
/// fallback. The kept line-era codes (<c>Need.RootRequired</c>, <c>Need.MinAge</c>, …) stay in <see cref="CaseDataErrors"/>.</summary>
internal static class NeedErrors
{
    public static readonly Error Moved = Error.Conflict("Need.Moved", "This need was just moved to another family. Try again.");
    public static readonly Error NotDraft = Error.Conflict("Need.NotDraft", "This need is final - only its notes can change.");
    public static readonly Error KindMismatch = Error.Conflict("Need.KindMismatch", "The need's type does not fit this document.");
    public static readonly Error ItemRequired = Error.BadRequest("Need.ItemRequired", "Choose the item and quantity of an inventory need.");
    public static readonly Error AmountRequired = Error.BadRequest("Need.AmountRequired", "Enter the amount of a finance need.");
    public static readonly Error FamilyInactive = Error.Conflict("Need.FamilyInactive", "The family is not active.");
    public static readonly Error ItemNotFound = Error.NotFound("Need.ItemNotFound", "The item was not found or is inactive.");
    public static readonly Error WarehouseNotFound = Error.NotFound("Need.WarehouseNotFound", "The warehouse was not found or is inactive.");
    public static readonly Error AccountNotFound = Error.NotFound("Need.AccountNotFound", "The account was not found.");
    public static readonly Error ExpenseCategoryNotFound = Error.NotFound("Need.ExpenseCategoryNotFound", "The expense category was not found.");

    /// <summary>{0} = the numbers of the documents that point at the need (D13).</summary>
    public static Error InUse(string documents) =>
        Error.Conflict("Need.InUse", "Other documents point at this need ({0}) - delete or cancel them first.") with { Args = [documents] };

    /// <summary>{0} = the Draft document's number (D24).</summary>
    public static Error HasLiveDocument(string documents) =>
        Error.Conflict("Need.HasLiveDocument", "A Draft document made from this need ({0}) waits to be finished - finish or cancel it first.") with { Args = [documents] };

    /// <summary>{0} = the need number, {1} = the Arabic names of the empty fields.</summary>
    public static Error Incomplete(string number, string fields) =>
        Error.Conflict("Need.Incomplete", "Need {0} is missing: {1}. Complete it first.") with { Args = [number, fields] };

    /// <summary>{0} = the free quantity now.</summary>
    public static Error NotAvailable(string free) =>
        Error.Conflict("Need.NotAvailable", "The free quantity of the item ({0}) is less than needed.") with { Args = [free] };
}
