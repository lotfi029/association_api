using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Csv;
using Finance.Contracts;
using Finance.Contracts.Reports;
using Finance.Domain.Enums;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Finance.Infrastructure.Endpoints;

/// <summary>Rev. 2 L8: <c>GET /api/finance/reports/position?asOf</c> «ما نملكه وما علينا» (<c>Finance.Reports.View</c>;
/// CSV needs <c>Reports.Export</c>).</summary>
internal sealed class PositionEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app) =>
        app.MapGet("/api/finance/reports/position", async (
                ICurrentUser user, IQueryHandler<GetPositionQuery, PositionReport> handler, CancellationToken ct, DateOnly? asOf = null, string? format = null) =>
            await FinanceReportEndpoints.Respond(user, format, _ => handler.HandleAsync(new GetPositionQuery(asOf), ct), PositionCsv.Report,
                r => $"position-{r.AsOf:yyyyMMdd}.csv"))
            .WithTags("Finance.Reports")
            .RequirePermission(FinancePermissions.Reports.View);
}

internal static class PositionCsv
{
    public static string Report(PositionReport r)
    {
        var lines = new List<string>
        {
            CsvFormat.Row("الصندوق", "النوع", "النقدية", "القروض لدى المستفيدين", "مستحقات لنا", "مستحقات علينا", "الصافي", "منها قروض قائمة عند البدء"),
        };
        foreach (PositionFundRow f in r.Funds)
        {
            lines.Add(CsvFormat.Row(FinanceReportCsv.FundName(f.FundNameAr, f.ParentFundId), FinanceEnumLabels.Ar<FundKind>(f.FundKind), f.Cash, f.Loans, f.OwedToUs, f.WeOwe, f.Net, f.OpeningLoans));
        }

        lines.Add(CsvFormat.Row($"الإجمالي في {CsvFormat.Date(r.AsOf)}", null, r.Cash, r.Loans, r.OwedToUs, r.WeOwe, r.Net, r.OpeningLoans));
        return string.Join(Environment.NewLine, lines) + Environment.NewLine;
    }
}
