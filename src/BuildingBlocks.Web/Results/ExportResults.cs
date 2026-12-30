using BuildingBlocks.Exports;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;
using SharedKernel;

namespace BuildingBlocks.Web.Results;

public static class ExportResults
{
    /// <summary>EXP-C: the file under its Arabic name, never kept by a cache; or the refusal.</summary>
    public static IResult ToDownload(this Result<ExportFile> result, HttpContext http)
    {
        if (result.IsFailure)
        {
            return result.ToProblem();
        }

        ExportFile file = result.Value!;
        var disposition = new ContentDispositionHeaderValue("attachment");
        disposition.SetHttpFileName(file.FileName);
        http.Response.Headers.ContentDisposition = disposition.ToString();
        http.Response.Headers.CacheControl = "no-store";
        return Microsoft.AspNetCore.Http.Results.File(file.Content, file.ContentType);
    }
}
