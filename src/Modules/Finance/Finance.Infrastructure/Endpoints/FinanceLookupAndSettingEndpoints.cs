using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Finance.Contracts;
using Finance.Contracts.Lookups;
using Finance.Contracts.Settings;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Finance.Infrastructure.Endpoints;

/// <summary>
/// Plan §3: the Finance pickers under <c>/api/finance/lookups</c>, gated "Finance.Transactions.View or
/// Finance.Sponsorships.View" (<c>RequireAnyPermission</c>) - a sponsorship screen needs an account picker without the
/// transaction register. And O9: <c>fin.Settings</c> under the borrowed <c>Settings.View</c>/<c>Settings.Update</c>, the
/// <c>InventorySettingsEndpoints</c> precedent.
/// </summary>
internal sealed class FinanceLookupAndSettingEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder lookups = app.MapGroup("/api/finance/lookups").WithTags("Finance.Lookups");

        lookups.MapGet("/accounts", async (
            IQueryHandler<GetAccountLookupQuery, IReadOnlyList<AccountLookupItem>> handler, CancellationToken ct,
            Guid? fundId = null, string? type = null, string? search = null) =>
            (await handler.HandleAsync(new GetAccountLookupQuery(fundId, type, search), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAnyPermission(FinancePermissions.Transactions.View, FinancePermissions.Sponsorships.View);

        lookups.MapGet("/categories", async (
            IQueryHandler<GetCategoryLookupQuery, IReadOnlyList<CategoryLookupItem>> handler, CancellationToken ct,
            string? direction = null, Guid? fundId = null) =>
            (await handler.HandleAsync(new GetCategoryLookupQuery(direction, fundId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAnyPermission(FinancePermissions.Transactions.View, FinancePermissions.Sponsorships.View);

        RouteGroupBuilder settings = app.MapGroup("/api/finance/settings").WithTags("Finance.Settings");

        settings.MapGet("/", async (IQueryHandler<GetFinanceSettingsQuery, IReadOnlyList<FinanceSettingItem>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetFinanceSettingsQuery(), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(BorrowedSettingsPermissions.View);

        settings.MapPut("/{key}", async (string key, SettingRequest request, ICommandHandler<UpdateFinanceSettingCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateFinanceSettingCommand(key, request.Value), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(BorrowedSettingsPermissions.Update);
    }

    private sealed record SettingRequest(string Value);
}
