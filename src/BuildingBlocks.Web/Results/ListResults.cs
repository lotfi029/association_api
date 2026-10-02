using BuildingBlocks.Pagination;
using Microsoft.AspNetCore.Http;

namespace BuildingBlocks.Web.Results;

/// <summary>
/// RV6 (review decision 5): the response for a bare-array list - the array exactly as before, plus <c>X-Total-Count</c>
/// (the full total when the handler paged, the item count when it did not). The header is exposed to the browser through
/// the CORS policy (<c>Api.DI</c>).
/// </summary>
public static class ListResults
{
    public const string TotalCountHeader = "X-Total-Count";

    public static IResult Ok<T>(IReadOnlyList<T> list, HttpContext http)
    {
        WriteTotal(list, http);
        return Microsoft.AspNetCore.Http.Results.Ok(list);
    }

    /// <summary>RV6: writes <c>X-Total-Count</c> for a list - an object report calls this for its paged rows (INV-F7, FIN-F6).</summary>
    public static void WriteTotal<T>(IReadOnlyList<T> list, HttpContext http)
    {
        int total = list is ITotalCount paged ? paged.TotalCount : list.Count;
        http.Response.Headers[TotalCountHeader] = total.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
