using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Files;
using BuildingBlocks.Web.Results;
using Finance.Contracts;
using Finance.Contracts.Sponsorships;
using Finance.Contracts.Transactions;
using Finance.Domain.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using SharedKernel;

namespace Finance.Infrastructure.Endpoints;

/// <summary>Plan §3 "Transactions": the register, one document, create income/expense/transfer, edit a draft, the workflow
/// (submit, approve, reject, cancel, reverse), the attachment, the history and my approvals queue. Every route carries
/// <c>.RequirePermission(...)</c> (AMS0001); scope (404) and state (409) are the handlers'.</summary>
internal sealed class TransactionEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder finance = app.MapGroup("/api/finance").WithTags("Finance.Transactions");

        finance.MapGet("/transactions", async (
            IQueryHandler<GetTransactionsQuery, TransactionPage> handler, CancellationToken ct,
            string? type = null, string? status = null, Guid? fundId = null, Guid? accountId = null, Guid? categoryId = null,
            Guid? kitchenId = null, Guid? seasonId = null, DateOnly? from = null, DateOnly? to = null, bool? needsReview = null,
            string? search = null, int page = 1, int size = 20) =>
            (await handler.HandleAsync(new GetTransactionsQuery(type, status, fundId, accountId, categoryId, kitchenId, seasonId, from, to, needsReview, search, page, size), ct))
                .Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.View);

        finance.MapGet("/transactions/{id:guid}", async (Guid id, IQueryHandler<GetTransactionQuery, TransactionDetail> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetTransactionQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.View);

        finance.MapGet("/approvals", async (IQueryHandler<GetApprovalsQuery, TransactionPage> handler, CancellationToken ct, int page = 1, int size = 20) =>
            (await handler.HandleAsync(new GetApprovalsQuery(page, size), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.Approve);

        finance.MapGet("/transactions/{id:guid}/history", async (Guid id, IQueryHandler<GetTransactionHistoryQuery, IReadOnlyList<TransactionHistoryItem>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetTransactionHistoryQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.View);

        finance.MapPost("/incomes", async (CreateIncomeCommand command, ICommandHandler<CreateIncomeCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/finance/transactions/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.Create);

        finance.MapPost("/expenses", async (CreateExpenseCommand command, ICommandHandler<CreateExpenseCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/finance/transactions/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.Create);

        finance.MapPost("/transfers", async (CreateTransferCommand command, ICommandHandler<CreateTransferCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/finance/transactions/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.Create);

        finance.MapPut("/transactions/{id:guid}", async (Guid id, UpdateRequest r, ICommandHandler<UpdateTransactionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateTransactionCommand(
                id, r.Date, r.Amount, r.AccountId, r.CategoryId, r.PaymentMethod, r.SourceSupplierId, r.SourceText, r.PayeeSupplierId,
                r.PayeeFamilyId, r.PayeeText, r.Reference, r.Notes, r.KitchenId, r.SeasonId, r.FromAccountId, r.ToAccountId), ct))
                .Match(Results.NoContent, x => x.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.Create);

        finance.MapPost("/transactions/{id:guid}/submit", async (Guid id, ICommandHandler<SubmitTransactionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SubmitTransactionCommand(id), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.Submit);

        finance.MapPost("/transactions/{id:guid}/approve", async (Guid id, ICommandHandler<ApproveTransactionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ApproveTransactionCommand(id), ct)).Match(() => Results.Ok(new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.Approve);

        finance.MapPost("/transactions/{id:guid}/reject", async (Guid id, ReasonRequest request, ICommandHandler<RejectTransactionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new RejectTransactionCommand(id, request.Reason ?? string.Empty), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.Approve);

        finance.MapPost("/transactions/{id:guid}/cancel", async (Guid id, ReasonRequest request, ICommandHandler<CancelTransactionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CancelTransactionCommand(id, request.Reason), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.Cancel);

        // RVF (H2): which «خصم من الرصيد» credits reversing this sponsor payment would cancel.
        finance.MapGet("/transactions/{id:guid}/sponsor-reversal-impact", async (Guid id, IQueryHandler<GetSponsorReversalImpactQuery, SponsorReversalImpact> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetSponsorReversalImpactQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.Reverse);

        finance.MapPost("/transactions/{id:guid}/reverse", async (Guid id, ReasonRequest request, ICommandHandler<ReverseTransactionCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ReverseTransactionCommand(id, request.Reason ?? string.Empty), ct))
                .Match(reversalId => Results.Created($"/api/finance/transactions/{reversalId}", new { id = reversalId }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.Reverse);

        finance.MapPut("/transactions/{id:guid}/attachment", async (
            Guid id, IFormFile file, IOptions<FileStorageOptions> fileOptions, ICommandHandler<UploadTransactionAttachmentCommand> handler, CancellationToken ct) =>
        {
            byte[]? content = await BoundedStreamReader.ReadAsync(file.OpenReadStream(), fileOptions.Value.MaxUploadBytes, ct);
            if (content is null)
            {
                return Result.Failure(TransactionErrors.AttachmentTooLarge).ToProblem();
            }

            Result result = await handler.HandleAsync(new UploadTransactionAttachmentCommand(id, content, file.FileName), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(FinancePermissions.Transactions.Create).DisableAntiforgery();

        finance.MapDelete("/transactions/{id:guid}/attachment", async (Guid id, ICommandHandler<RemoveTransactionAttachmentCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new RemoveTransactionAttachmentCommand(id), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.Create);

        finance.MapGet("/transactions/{id:guid}/attachment", async (Guid id, IQueryHandler<GetTransactionAttachmentQuery, TransactionAttachmentFile> handler, CancellationToken ct) =>
        {
            Result<TransactionAttachmentFile> result = await handler.HandleAsync(new GetTransactionAttachmentQuery(id), ct);
            return result.Match(f => Results.File(f.FullPath, f.ContentType, f.FileName), r => r.ToProblem());
        }).RequirePermission(FinancePermissions.Transactions.View);
    }

    private sealed record ReasonRequest(string? Reason);

    private sealed record UpdateRequest(
        DateOnly Date, decimal Amount, Guid? AccountId, Guid? CategoryId, string? PaymentMethod, Guid? SourceSupplierId, string? SourceText,
        Guid? PayeeSupplierId, Guid? PayeeFamilyId, string? PayeeText, string? Reference, string? Notes, Guid? KitchenId, Guid? SeasonId,
        Guid? FromAccountId, Guid? ToAccountId);
}
