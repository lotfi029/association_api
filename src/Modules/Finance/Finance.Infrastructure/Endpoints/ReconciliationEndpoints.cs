using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Finance.Contracts;
using Finance.Contracts.Reconciliations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Finance.Infrastructure.Endpoints;

/// <summary>Plan §3 "Reconciliation" (F7): reads under <c>Reconciliation.View</c>, preparation steps under
/// <c>Reconciliation.Prepare</c>, approve under <c>Reconciliation.Approve</c>.</summary>
internal sealed class ReconciliationEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/finance/reconciliations").WithTags("Finance.Reconciliation");

        group.MapGet("/", async (
            IQueryHandler<GetReconciliationsQuery, ReconciliationPage> handler, CancellationToken ct,
            Guid? accountId = null, string? status = null, int page = 1, int size = 50) =>
            (await handler.HandleAsync(new GetReconciliationsQuery(accountId, status, page, size), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Reconciliation.View);

        group.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetReconciliationQuery, ReconciliationDetail> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetReconciliationQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Reconciliation.View);

        group.MapGet("/{id:guid}/candidates", async (
            Guid id, IQueryHandler<GetReconciliationCandidatesQuery, IReadOnlyList<ReconciliationCandidate>> handler, HttpContext http, CancellationToken ct, int? page = null, int? pageSize = null) =>
            (await handler.HandleAsync(new GetReconciliationCandidatesQuery(id, page, pageSize), ct)).Match(list => ListResults.Ok(list, http), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Reconciliation.View);

        group.MapPost("/", async (CreateReconciliationCommand command, ICommandHandler<CreateReconciliationCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/finance/reconciliations/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Reconciliation.Prepare);

        group.MapPut("/{id:guid}/cash-count", async (Guid id, CashCountRequest request, ICommandHandler<SetCashCountCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetCashCountCommand(id, request.Lines), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Reconciliation.Prepare);

        group.MapPut("/{id:guid}/statement-balance", async (
            Guid id, StatementBalanceRequest request, ICommandHandler<SetStatementBalanceCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetStatementBalanceCommand(id, request.StatementBalance), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Reconciliation.Prepare);

        group.MapPut("/{id:guid}/cleared-items", async (Guid id, ClearedItemsRequest request, ICommandHandler<SetClearedItemsCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetClearedItemsCommand(id, request.LedgerEntryIds), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Reconciliation.Prepare);

        group.MapPost("/{id:guid}/submit", async (Guid id, OptionalReasonRequest? request, ICommandHandler<SubmitReconciliationCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SubmitReconciliationCommand(id, request?.Reason), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Reconciliation.Prepare);

        group.MapPost("/{id:guid}/return-to-draft", async (Guid id, ICommandHandler<ReturnReconciliationToDraftCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ReturnReconciliationToDraftCommand(id), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Reconciliation.Prepare);

        group.MapPost("/{id:guid}/approve", async (
            Guid id, ICommandHandler<ApproveReconciliationCommand, ReconciliationApproved> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ApproveReconciliationCommand(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Reconciliation.Approve);

        group.MapPost("/{id:guid}/cancel", async (Guid id, OptionalReasonRequest? request, ICommandHandler<CancelReconciliationCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CancelReconciliationCommand(id, request?.Reason), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Reconciliation.Prepare);
    }

    private sealed record CashCountRequest(IReadOnlyList<CashCountLineInput> Lines);

    private sealed record StatementBalanceRequest(decimal StatementBalance);

    private sealed record ClearedItemsRequest(IReadOnlyList<Guid> LedgerEntryIds);

    private sealed record OptionalReasonRequest(string? Reason);
}
