using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Finance.Contracts;
using Finance.Contracts.Accounts;
using Finance.Contracts.Categories;
using Finance.Contracts.Funds;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Finance.Infrastructure.Endpoints;

/// <summary>F2 (plan §3): funds, fund access, accounts and categories under <c>/api/finance</c>. Every route carries
/// <c>.RequirePermission(...)</c> (AMS0001); fund scope (404) and state (409) are the handlers' job.</summary>
internal sealed class FundAccountCategoryEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        MapFunds(app.MapGroup("/api/finance/funds").WithTags("Finance.Funds"));
        MapAccounts(app.MapGroup("/api/finance/accounts").WithTags("Finance.Accounts"));
        MapCategories(app.MapGroup("/api/finance/categories").WithTags("Finance.Categories"));
    }

    private static void MapFunds(RouteGroupBuilder funds)
    {
        funds.MapGet("/", async (IQueryHandler<GetFundsQuery, IReadOnlyList<FundSummary>> handler, CancellationToken ct, bool includeInactive = false) =>
            (await handler.HandleAsync(new GetFundsQuery(includeInactive), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Funds.View);

        funds.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetFundQuery, FundSummary> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetFundQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Funds.View);

        funds.MapGet("/{id:guid}/documents", async (
            Guid id, HttpContext http, IQueryHandler<GetFundDocumentsQuery, IReadOnlyList<FundDocumentRow>> handler, CancellationToken ct,
            DateOnly? from = null, DateOnly? to = null, string? search = null, int? page = null, int? size = null) =>
            (await handler.HandleAsync(new GetFundDocumentsQuery(id, from, to, search, page, size), ct))
                .Match(list => ListResults.Ok(list, http), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.View);

        funds.MapPost("/", async (CreateFundCommand command, ICommandHandler<CreateFundCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/finance/funds/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Funds.Manage);

        funds.MapPut("/{id:guid}", async (Guid id, FundRequest request, ICommandHandler<UpdateFundCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateFundCommand(id, request.NameAr, request.Notes), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Funds.Manage);

        funds.MapPost("/{id:guid}/status", async (Guid id, FundStatusRequest request, ICommandHandler<SetFundActiveCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetFundActiveCommand(id, request.IsActive, request.ConfirmWaiting ?? false), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Funds.Manage);

        funds.MapPut("/{id:guid}/allow-negative", async (Guid id, AllowNegativeRequest request, ICommandHandler<SetFundAllowNegativeCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetFundAllowNegativeCommand(id, request.AllowNegative), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Funds.AllowNegative);

        funds.MapPut("/{id:guid}/module", async (Guid id, FundModuleRequest request, ICommandHandler<SetFundModuleCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetFundModuleCommand(id, request.Module), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Funds.Manage);

        funds.MapGet("/{id:guid}/changes", async (Guid id, IQueryHandler<GetFundChangesQuery, IReadOnlyList<FundChange>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetFundChangesQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Funds.View);

        funds.MapGet("/{id:guid}/access", async (Guid id, IQueryHandler<GetFundAccessQuery, IReadOnlyList<FundAccessItem>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetFundAccessQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Funds.AssignAccess);

        funds.MapPut("/{id:guid}/access", async (Guid id, FundAccessRequest request, ICommandHandler<SetFundAccessCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetFundAccessCommand(id, request.EmployeeIds ?? []), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Funds.AssignAccess);
    }

    private static void MapAccounts(RouteGroupBuilder accounts)
    {
        accounts.MapGet("/", async (
            IQueryHandler<GetAccountsQuery, IReadOnlyList<AccountSummary>> handler, CancellationToken ct,
            Guid? fundId = null, string? type = null, bool activeOnly = false) =>
            (await handler.HandleAsync(new GetAccountsQuery(fundId, type, activeOnly), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Accounts.View);

        accounts.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetAccountQuery, AccountDetail> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetAccountQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Accounts.View);

        accounts.MapPost("/", async (CreateAccountCommand command, ICommandHandler<CreateAccountCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/finance/accounts/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Accounts.Manage);

        accounts.MapPut("/{id:guid}", async (Guid id, AccountRequest request, ICommandHandler<UpdateAccountCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateAccountCommand(
                id, request.NameAr, request.FundId, request.BankName, request.BankBranch, request.AccountNumber, request.Iban,
                request.CustodianEmployeeId, request.OpeningBalance, request.OpeningDate, request.Notes), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Accounts.Manage);

        accounts.MapPost("/{id:guid}/status", async (Guid id, StatusRequest request, ICommandHandler<SetAccountActiveCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetAccountActiveCommand(id, request.IsActive), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Accounts.Manage);

        accounts.MapPost("/{id:guid}/main", async (Guid id, MainAccountRequest request, ICommandHandler<SetMainAccountCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetMainAccountCommand(id, request.IsMain), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Accounts.Manage);
    }

    private static void MapCategories(RouteGroupBuilder categories)
    {
        categories.MapGet("/", async (
            IQueryHandler<GetCategoriesQuery, IReadOnlyList<CategorySummary>> handler, CancellationToken ct,
            string? direction = null, string? appliesTo = null, bool includeInactive = false) =>
            (await handler.HandleAsync(new GetCategoriesQuery(direction, appliesTo, includeInactive), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Categories.View);

        categories.MapPost("/", async (CreateCategoryCommand command, ICommandHandler<CreateCategoryCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/finance/categories/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Categories.Manage);

        categories.MapPut("/{id:guid}", async (Guid id, CategoryRequest request, ICommandHandler<UpdateCategoryCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateCategoryCommand(id, request.NameAr, request.AppliesTo, request.ParentId), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Categories.Manage);

        categories.MapPost("/{id:guid}/status", async (Guid id, StatusRequest request, ICommandHandler<SetCategoryActiveCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetCategoryActiveCommand(id, request.IsActive), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Categories.Manage);
    }

    private sealed record FundRequest(string NameAr, string? Notes);

    private sealed record StatusRequest(bool IsActive);

    private sealed record MainAccountRequest(bool IsMain);

    private sealed record FundStatusRequest(bool IsActive, bool? ConfirmWaiting = null);

    private sealed record AllowNegativeRequest(bool AllowNegative);

    private sealed record FundModuleRequest(string? Module);

    private sealed record FundAccessRequest(IReadOnlyList<Guid>? EmployeeIds);

    private sealed record AccountRequest(
        string NameAr, Guid? FundId, string? BankName, string? BankBranch, string? AccountNumber, string? Iban,
        Guid? CustodianEmployeeId, decimal OpeningBalance, DateOnly OpeningDate, string? Notes);

    private sealed record CategoryRequest(string NameAr, string AppliesTo, Guid? ParentId);
}
