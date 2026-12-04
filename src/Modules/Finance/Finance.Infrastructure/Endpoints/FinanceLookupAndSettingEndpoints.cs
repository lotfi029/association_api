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
/// Plan §3: the Finance pickers under <c>/api/finance/lookups</c>, gated <c>Finance.Transactions.View</c>. And O9: <c>fin.Settings</c> under the borrowed <c>Settings.View</c>/<c>Settings.Update</c>, the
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
            .RequirePermission(FinancePermissions.Transactions.View);

        lookups.MapGet("/categories", async (
            IQueryHandler<GetCategoryLookupQuery, IReadOnlyList<CategoryLookupItem>> handler, CancellationToken ct,
            string? direction = null, Guid? fundId = null) =>
            (await handler.HandleAsync(new GetCategoryLookupQuery(direction, fundId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.View);

        // F6: the dimension pickers, same gate. Ids-mode (?ids=...) resolves inactive rows too; search-mode is active-only
        lookups.MapGet("/beneficiaries", async (
            IQueryHandler<GetFinanceFamilyLookupQuery, IReadOnlyList<FinanceFamilyLookupItem>> handler, CancellationToken ct,
            string? search = null, Guid[]? ids = null, int take = 20) =>
            (await handler.HandleAsync(new GetFinanceFamilyLookupQuery(search, ids, take), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.View);

        // PNK D14: kitchens and seasons are gone - the two pickers answer 410 for one release.
        foreach (string gone in new[] { "/kitchens", "/seasons" })
        {
            lookups.MapGet(gone, () => Results.Problem(statusCode: StatusCodes.Status410Gone, title: "Route.Gone", detail: "لم يعد هذا المسار متاحًا."))
                .RequirePermission(FinancePermissions.Transactions.View);
        }

        // WA (web chain, G-A1): the employee picker of the fund access list and of an account's custodian - the only
        // employee read a Finance role can reach (HR's /api/employees needs HR.Employees.View). Same ids/search split.
        // R2-FIX-2 (F-1): also the asset custodian picker (Finance.Assets.Manage).
        lookups.MapGet("/employees", async (
            IQueryHandler<GetFinanceEmployeeLookupQuery, IReadOnlyList<EmployeeLookupItem>> handler, CancellationToken ct,
            string? search = null, Guid[]? ids = null, int take = 20) =>
            (await handler.HandleAsync(new GetFinanceEmployeeLookupQuery(search, ids, take), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAnyPermission(FinancePermissions.Funds.AssignAccess, FinancePermissions.Accounts.Manage, FinancePermissions.Assets.Manage);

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
