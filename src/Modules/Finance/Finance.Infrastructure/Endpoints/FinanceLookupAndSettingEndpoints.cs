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

        // F6: the dimension pickers, same gate. Ids-mode (?ids=...) resolves inactive rows too; search-mode is active-only
        // (seasons: every status).
        lookups.MapGet("/beneficiaries", async (
            IQueryHandler<GetFinanceBeneficiaryLookupQuery, IReadOnlyList<FinanceBeneficiaryLookupItem>> handler, CancellationToken ct,
            string? search = null, Guid[]? ids = null, int take = 20) =>
            (await handler.HandleAsync(new GetFinanceBeneficiaryLookupQuery(search, ids, take), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAnyPermission(FinancePermissions.Transactions.View, FinancePermissions.Sponsorships.View);

        // FAM-A6 (A6-1): one family's active members for the sponsorship form's «الفرد المكفول» select. Gated on the form's
        // own gate, Finance.Sponsorships.Manage, ONLY - member names (orphans' above all) are more personal than the family
        // picker, so it is not opened to Transactions.View or Sponsorships.View. /api/beneficiaries/* is not widened.
        lookups.MapGet("/beneficiaries/{familyId:guid}/members", async (
            Guid familyId, IQueryHandler<GetFinanceFamilyMembersLookupQuery, IReadOnlyList<FinanceFamilyMemberLookupItem>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetFinanceFamilyMembersLookupQuery(familyId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.Manage);

        lookups.MapGet("/kitchens", async (
            IQueryHandler<GetFinanceKitchenLookupQuery, IReadOnlyList<FinanceKitchenLookupItem>> handler, CancellationToken ct,
            string? search = null, Guid[]? ids = null, int take = 20) =>
            (await handler.HandleAsync(new GetFinanceKitchenLookupQuery(search, ids, take), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAnyPermission(FinancePermissions.Transactions.View, FinancePermissions.Sponsorships.View);

        lookups.MapGet("/seasons", async (
            IQueryHandler<GetFinanceSeasonLookupQuery, IReadOnlyList<FinanceSeasonLookupItem>> handler, CancellationToken ct,
            Guid? kitchenId = null, string? search = null, Guid[]? ids = null, int take = 20) =>
            (await handler.HandleAsync(new GetFinanceSeasonLookupQuery(kitchenId, search, ids, take), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAnyPermission(FinancePermissions.Transactions.View, FinancePermissions.Sponsorships.View);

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
