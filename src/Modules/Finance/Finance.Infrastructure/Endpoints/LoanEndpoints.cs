using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Finance.Contracts;
using Finance.Contracts.Loans;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Finance.Infrastructure.Endpoints;

/// <summary>Rev. 2 L3+: the loan lifecycle under <c>/api/finance/loans</c>. Register, edit, cancel and the payout request
/// need <c>Finance.Loans.Manage</c>; the concurrent-loan approval <c>Finance.Loans.Approve</c>. Fund scope (404) and the
/// loan's state (409) are the handlers' job.</summary>
internal sealed class LoanEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder loans = app.MapGroup("/api/finance/loans").WithTags("Finance.Loans");

        loans.MapPost("/", async (RegisterLoanCommand command, ICommandHandler<RegisterLoanCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/finance/loans/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Manage);

        loans.MapPut("/{id:guid}", async (Guid id, LoanRequest request, ICommandHandler<UpdateLoanCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateLoanCommand(id, request.ProjectId, request.RegistrationDate, request.ExecutionDateOverride, request.Guarantor, request.Notes), ct))
                .Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Manage);

        loans.MapPost("/{id:guid}/approve", async (Guid id, ICommandHandler<ApproveConcurrentLoanCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ApproveConcurrentLoanCommand(id), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Approve);

        loans.MapPost("/{id:guid}/cancel", async (Guid id, ReasonRequest request, ICommandHandler<CancelLoanCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CancelLoanCommand(id, request.Reason), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Manage);

        loans.MapPost("/{id:guid}/payout", async (Guid id, PayoutRequest request, ICommandHandler<RequestLoanPayoutCommand, LoanDocumentResult> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new RequestLoanPayoutCommand(id, request.AccountId, request.Date, request.Method, request.Reference), ct))
                .Match(r => Results.Created($"/api/finance/transactions/{r.TransactionId}", r), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Manage);
    }

    private sealed record LoanRequest(Guid ProjectId, DateOnly RegistrationDate, DateOnly? ExecutionDateOverride, GuarantorInput? Guarantor, string? Notes);

    private sealed record ReasonRequest(string Reason);

    private sealed record PayoutRequest(Guid AccountId, DateOnly? Date, string? Method, string? Reference);
}
