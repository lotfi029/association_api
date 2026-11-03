using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Finance.Contracts;
using Finance.Contracts.Sponsorships;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Infrastructure.Endpoints;

/// <summary>
/// SPM (plan §6): the monthly sponsorship reads and money writes. Lists are a bare JSON array + <c>X-Total-Count</c> (RV6).
/// Months are dates (any day; the first of the month is used). <c>?today=</c> is honoured in Development only (D-11), so the
/// runner can prove the switch day.
/// </summary>
internal sealed class SponsorMonthEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder finance = app.MapGroup("/api/finance").WithTags("Finance.Sponsorships");

        finance.MapGet("/sponsorships/month", async (
            HttpContext http, IQueryHandler<GetSponsorMonthDashboardQuery, SponsorMonthDashboard> handler, CancellationToken ct,
            DateOnly? month = null, Guid? fundId = null, DateOnly? today = null, DateTimeOffset? now = null) =>
            (await handler.HandleAsync(new GetSponsorMonthDashboardQuery(month, fundId, DevToday(http, today, now)), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.View);

        finance.MapGet("/sponsorships/month/sponsors", async (
            HttpContext http, IQueryHandler<GetSponsorMonthRowsQuery, (IReadOnlyList<SponsorMonthRow> Items, int Total)> handler, CancellationToken ct,
            DateOnly? month = null, Guid? fundId = null, string? search = null, string? status = null, string? sort = null, int page = 1,
            int pageSize = 20, DateOnly? today = null, DateTimeOffset? now = null) =>
            Paged(http, await handler.HandleAsync(
                new GetSponsorMonthRowsQuery(month, fundId, search, status, sort, page, pageSize, DevToday(http, today, now)), ct)))
            .RequirePermission(FinancePermissions.Sponsorships.View);

        // F1: one sponsor's row of /sponsors (same shape, money null without Finance.Sponsorships.View).
        finance.MapGet("/sponsors/{supplierId:guid}", async (Guid supplierId, IQueryHandler<GetSponsorQuery, SponsorListItem> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetSponsorQuery(supplierId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAnyPermission(SuppliersPermissions.Suppliers.View, FinancePermissions.Sponsorships.View);

        finance.MapGet("/sponsors/{supplierId:guid}/month", async (
            HttpContext http, Guid supplierId, IQueryHandler<GetSponsorMonthQuery, SponsorMonthDetail> handler, CancellationToken ct,
            DateOnly? month = null, DateOnly? today = null, DateTimeOffset? now = null) =>
            (await handler.HandleAsync(new GetSponsorMonthQuery(supplierId, month, DevToday(http, today, now)), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.View);

        finance.MapGet("/sponsors/{supplierId:guid}/months", async (
            HttpContext http, Guid supplierId, IQueryHandler<GetSponsorPastMonthsQuery, IReadOnlyList<SponsorPastMonth>> handler, CancellationToken ct,
            int take = 12, DateOnly? today = null, DateTimeOffset? now = null) =>
            (await handler.HandleAsync(new GetSponsorPastMonthsQuery(supplierId, take, DevToday(http, today, now)), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.View);

        finance.MapGet("/sponsors/{supplierId:guid}/ledger", async (
            HttpContext http, Guid supplierId, IQueryHandler<GetSponsorLedgerQuery, (IReadOnlyList<SponsorLedgerLine> Items, int Total)> handler,
            CancellationToken ct, int page = 1, int pageSize = 20) =>
            Paged(http, await handler.HandleAsync(new GetSponsorLedgerQuery(supplierId, page, pageSize), ct)))
            .RequirePermission(FinancePermissions.Sponsorships.View);

        finance.MapPost("/sponsors/{supplierId:guid}/payments", async (
            Guid supplierId, SponsorPaymentRequest r, ICommandHandler<RecordSponsorPaymentCommand, SponsorPaymentResult> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new RecordSponsorPaymentCommand(
                supplierId, r.Amount, r.Date, r.AccountId, r.PaymentMethod, r.Reference, r.Notes, r.Month, r.MonthAmount ?? 0m), ct))
                .Match(x => Results.Created($"/api/finance/transactions/{x.TransactionId}", x), e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.RecordPayment);

        finance.MapPost("/sponsors/{supplierId:guid}/apply-balance", async (
            Guid supplierId, ApplyBalanceRequest r, ICommandHandler<ApplySponsorBalanceCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ApplySponsorBalanceCommand(supplierId, r.Month, r.Amount, r.FundId), ct))
                .Match(id => Results.Created($"/api/finance/sponsor-credits/{id}", new { id }), e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.Manage);

        finance.MapPost("/sponsor-credits/{id:guid}/cancel", async (Guid id, ICommandHandler<CancelSponsorCreditCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CancelSponsorCreditCommand(id), ct)).Match(Results.NoContent, e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.Manage);

        finance.MapGet("/sponsorship-needs/waiting", async (
            HttpContext http, IQueryHandler<GetWaitingSponsorshipNeedsQuery, (IReadOnlyList<WaitingSponsorshipNeed> Items, int Total)> handler,
            CancellationToken ct, int page = 1, int pageSize = 20) =>
            Paged(http, await handler.HandleAsync(new GetWaitingSponsorshipNeedsQuery(page, pageSize), ct)))
            .RequirePermission(FinancePermissions.Sponsorships.View);

        finance.MapGet("/sponsorship-needs/family/{familyId:guid}", async (
            Guid familyId, IQueryHandler<GetFamilySponsorshipLinesQuery, IReadOnlyList<FamilySponsorshipLine>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetFamilySponsorshipLinesQuery(familyId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.View);

        finance.MapGet("/sponsorship-needs/waiting-counts", async (
            IQueryHandler<GetSponsorshipWaitingCountsQuery, IReadOnlyDictionary<Guid, int>> handler, CancellationToken ct, string? familyIds = null) =>
        {
            List<Guid> ids = [.. (familyIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => Guid.TryParse(x, out Guid g) ? g : Guid.Empty).Where(g => g != Guid.Empty)];
            return (await handler.HandleAsync(new GetSponsorshipWaitingCountsQuery(ids), ct)).Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(FinancePermissions.Sponsorships.View);
    }

    private static IResult Paged<T>(HttpContext http, Result<(IReadOnlyList<T> Items, int Total)> result)
    {
        if (result.IsFailure)
        {
            return result.ToProblem();
        }

        http.Response.Headers["X-Total-Count"] = result.Value.Total.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Results.Ok(result.Value.Items);
    }

    /// <summary>D-11/S4: Development only - <c>?today=</c> (a date) or <c>?now=</c> (an instant, turned into the organisation's
    /// local date exactly like the real clock, so the runner proves that the 20th 23:30 Cairo is still the 20th).</summary>
    private static DateOnly? DevToday(HttpContext http, DateOnly? today, DateTimeOffset? now)
    {
        if (!http.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment())
        {
            return null;
        }

        return today ?? (now is DateTimeOffset n ? BuildingBlocks.OrganizationCalendar.ToLocalDate(n) : null);
    }

    private sealed record SponsorPaymentRequest(
        decimal Amount, DateOnly Date, Guid AccountId, string? PaymentMethod, string? Reference, string? Notes, DateOnly? Month, decimal? MonthAmount);

    private sealed record ApplyBalanceRequest(DateOnly Month, decimal Amount, Guid? FundId);
}
