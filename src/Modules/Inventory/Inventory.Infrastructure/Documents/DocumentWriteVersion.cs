using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Domain.Errors;
using Inventory.Infrastructure.Access;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SharedKernel;

namespace Inventory.Infrastructure.Documents;

/// <summary>
/// INV3-W AF-8 (web WC7): stale-edit detection on the five documents. A write may name the version it was made from in
/// <c>If-Match</c> - the document row's <c>xmin</c>, which <c>GET</c> returns as <c>DocumentDetail.Version</c> and every
/// document write returns as <c>ETag</c>. <see cref="DocumentVersionFilter"/> carries it to <c>DocumentLoad.ForWriteAsync</c>
/// through this async-local value, where it is compared AFTER the row's <c>FOR UPDATE</c>, so two writes from the same
/// version are serialized and the second answers 409 <c>Doc.Stale</c>. No <c>If-Match</c>, no check (internal callers,
/// the API's own proofs). A line write touches the document row (<c>MarkLinesChanged</c>), so lines move the version too.
/// </summary>
internal static class DocumentWriteVersion
{
    private static readonly AsyncLocal<(Guid Id, uint Version)?> Current = new();

    /// <summary>The version the caller expects for <paramref name="documentId"/>, or null (no check).</summary>
    public static uint? ExpectedFor(Guid documentId) => Current.Value is { } v && v.Id == documentId ? v.Version : null;

    public static IDisposable Expect(Guid documentId, uint version)
    {
        Current.Value = (documentId, version);
        return new Reset();
    }

    private sealed class Reset : IDisposable
    {
        public void Dispose() => Current.Value = null;
    }

    /// <summary><c>"123"</c>, <c>W/"123"</c> or <c>123</c> → 123.</summary>
    public static bool TryParse(string? header, out uint version)
    {
        version = 0;
        if (string.IsNullOrWhiteSpace(header))
        {
            return false;
        }

        string raw = header.Trim();
        if (raw.StartsWith("W/", StringComparison.Ordinal))
        {
            raw = raw[2..];
        }

        return uint.TryParse(raw.Trim('"'), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out version);
    }

    public static string Format(uint version) => $"\"{version.ToString(System.Globalization.CultureInfo.InvariantCulture)}\"";
}

/// <summary>INV3-W AF-8: reads <c>If-Match</c> on a document write and returns the document's new version as
/// <c>ETag</c> afterwards (the web chains header → lines → submit on it). Reads pass through.</summary>
internal sealed class DocumentVersionFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        HttpContext http = context.HttpContext;
        if (HttpMethods.IsGet(http.Request.Method) || !Guid.TryParse(http.Request.RouteValues["id"] as string, out Guid id))
        {
            return await next(context);
        }

        object? result;
        string? ifMatch = http.Request.Headers.IfMatch.ToString();
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            result = await next(context);
        }
        else if (!DocumentWriteVersion.TryParse(ifMatch, out uint expected))
        {
            return Result.Failure(StockErrors.DocVersionInvalid).ToProblem();
        }
        else
        {
            using (DocumentWriteVersion.Expect(id, expected))
            {
                result = await next(context);
            }
        }

        // The new version, read through the caller's warehouse scope (the write already passed its gate; out of scope = no ETag).
        InventoryDbContext db = http.RequestServices.GetRequiredService<InventoryDbContext>();
        IWarehouseContext warehouses = http.RequestServices.GetRequiredService<IWarehouseContext>();
        uint? now = await db.StockDocuments.AsNoTracking().ApplyWarehouseScope(warehouses).Where(d => d.Id == id)
            .Select(d => (uint?)EF.Property<uint>(d, "xmin")).FirstOrDefaultAsync(http.RequestAborted);
        if (now is { } version && !http.Response.HasStarted)
        {
            http.Response.Headers.ETag = DocumentWriteVersion.Format(version);
        }

        return result;
    }
}
