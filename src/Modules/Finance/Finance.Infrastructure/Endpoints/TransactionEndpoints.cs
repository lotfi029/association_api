using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Files;
using BuildingBlocks.Web.Results;
using Finance.Contracts;
using Finance.Contracts.Needs;
using Finance.Contracts.Transactions;
using Finance.Domain.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using SharedKernel;

namespace Finance.Infrastructure.Endpoints;

/// <summary>Plan §3 "Transactions": the register, one document, create income/expense/transfer, edit a draft, the workflow
/// (submit, approve, reject, cancel, reverse, review), the attachment, the history and my approvals queue. Every route carries
/// <c>.RequirePermission(...)</c> (AMS0001); scope (404) and state (409) are the handlers'.</summary>
internal sealed class TransactionEndpoints : IEndpoint
{
    public sealed record UndoNeedRequest(Guid NeedId, string? Reason, ShortFundAnswer? Consent = null);

    public sealed record NeedIdsRequest(IReadOnlyList<Guid>? NeedIds, IReadOnlyList<NeedAccountChoice>? Accounts = null, FundConsent? Consent = null)
    {
        /// <summary>The confirmation's account per need (the last one wins); null when nothing was changed.</summary>
        public IReadOnlyDictionary<Guid, Guid>? Chosen() => Accounts is not { Count: > 0 } list
            ? null
            : list.GroupBy(a => a.NeedId).ToDictionary(g => g.Key, g => g.Last().AccountId);
    }

    public sealed record NeedAccountChoice(Guid NeedId, Guid AccountId);

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder finance = app.MapGroup("/api/finance").WithTags("Finance.Transactions");

        finance.MapGet("/transactions", async (
            IQueryHandler<GetTransactionsQuery, TransactionPage> handler, CancellationToken ct,
            string? type = null, string? status = null, Guid? fundId = null, Guid? accountId = null, Guid? categoryId = null,
            DateOnly? from = null, DateOnly? to = null, bool? needsReview = null,
            string? search = null, int page = 1, int size = 20, string? partyType = null, Guid? partyId = null, bool? needsAction = null,
            bool? createdByMe = null, string? source = null, Guid? supplierId = null) =>
            (await handler.HandleAsync(new GetTransactionsQuery(type, status, fundId, accountId, categoryId, from, to, needsReview, search, page, size, partyType, partyId, needsAction, createdByMe, source, supplierId), ct))
                .Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.View);

        finance.MapGet("/transactions/{id:guid}", async (Guid id, IQueryHandler<GetTransactionQuery, TransactionDetail> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetTransactionQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.View);

        // NOAPP: the approvals queue is gone - a document is posted by its submit.
        ApprovalGone.MapGet(finance, "/approvals", "GET /api/finance/transactions?status=Draft");

        finance.MapGet("/transactions/{id:guid}/history", async (Guid id, IQueryHandler<GetTransactionHistoryQuery, IReadOnlyList<TransactionHistoryItem>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetTransactionHistoryQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.View);

        finance.MapPost("/incomes", async (CreateIncomeCommand command, ICommandHandler<CreateIncomeCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/finance/transactions/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.Create);

        finance.MapPost("/expenses", async (CreateExpenseCommand command, ICommandHandler<CreateExpenseCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/finance/transactions/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.Create);

        // NWF N3 (04): «تنفيذ» of money needs - 200 with what was made and what was refused per need (no If-Match: it creates).
        // «/preview»: the same checks and plan, nothing written (the confirmation before «تنفيذ»).
        foreach (bool preview in new[] { false, true })
        {
            finance.MapPost("/expenses/from-needs" + (preview ? "/preview" : ""), async (
                NeedIdsRequest request, ICommandHandler<ExpenseFromNeedsCommand, NeedExpenseResult> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new ExpenseFromNeedsCommand(request.NeedIds ?? [], request.Chosen(), preview, request.Consent), ct)).Match(Results.Ok, r => r.ToProblem()))
                .RequirePermission(FinancePermissions.Transactions.Create);
        }

        // «عكس» from a need: the preview names every need of the expense; the call reverses and posts, or changes nothing.
        foreach (bool preview in new[] { false, true })
        {
            finance.MapPost("/expenses/undo-need" + (preview ? "/preview" : ""), async (
                UndoNeedRequest request, ICommandHandler<UndoNeedExpenseCommand, NeedUndoResult> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new UndoNeedExpenseCommand(request.NeedId, request.Reason ?? string.Empty, preview, request.Consent), ct)).Match(Results.Ok, r => r.ToProblem()))
                .RequirePermission(FinancePermissions.Transactions.Reverse);
        }

        finance.MapPost("/transfers", async (CreateTransferCommand command, ICommandHandler<CreateTransferCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/finance/transactions/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.Create);

        // «تحويل بين الصناديق»: from one fund to another on one account; a Draft, posted like any other.
        finance.MapPost("/fund-transfers", async (CreateFundTransferCommand command, ICommandHandler<CreateFundTransferCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/finance/transactions/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.Create);

        finance.MapPut("/transactions/{id:guid}", async (Guid id, UpdateRequest r, ICommandHandler<UpdateTransactionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateTransactionCommand(
                id, r.Date, r.Amount, r.AccountId, r.CategoryId, r.PaymentMethod, r.SourceSupplierId, r.SourceText, r.PayeeSupplierId,
                r.PayeeFamilyId, r.PayeeText, r.Reference, r.Notes, r.FromAccountId, r.ToAccountId, r.FundId, r.ToFundId), ct))
                .Match(Results.NoContent, x => x.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.Create);

        finance.MapPost("/transactions/{id:guid}/submit", async (Guid id, SubmitRequest? request, ICommandHandler<SubmitTransactionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SubmitTransactionCommand(id, request?.Consent), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.Submit);

        // One document, several, or all that wait on a fund. The handler decides per document who may move it.
        finance.MapPost("/transactions/change-fund", async (
            ChangeTransactionsFundCommand command, ICommandHandler<ChangeTransactionsFundCommand, ChangeFundResult> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAnyPermission(FinancePermissions.Transactions.Create, FinancePermissions.Funds.Manage);

        ApprovalGone.Map(finance, "/transactions/{id:guid}/approve", "POST /api/finance/transactions/{id}/submit");
        ApprovalGone.Map(finance, "/transactions/{id:guid}/reject", "POST /api/finance/transactions/{id}/cancel");

        finance.MapPost("/transactions/{id:guid}/cancel", async (Guid id, ReasonRequest request, ICommandHandler<CancelTransactionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CancelTransactionCommand(id, request.Reason), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.Cancel);

        // `post`: true makes and posts the reversal in one step (the handler asks for Transactions.Submit too); without it, a Draft.
        finance.MapPost("/transactions/{id:guid}/reverse", async (Guid id, ReverseRequest request, ICommandHandler<ReverseTransactionCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ReverseTransactionCommand(id, request.Reason ?? string.Empty, request.Post ?? false, request.Consent), ct))
                .Match(reversalId => Results.Created($"/api/finance/transactions/{reversalId}", new { id = reversalId }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Transactions.Reverse);

        // «تمت المراجعة»: a loan collection's review stays on POST /api/finance/loans/collections/{transactionId}/review.
        finance.MapPost("/transactions/{id:guid}/review", async (Guid id, ICommandHandler<ReviewTransactionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ReviewTransactionCommand(id), ct)).Match(Results.NoContent, r => r.ToProblem()))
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

    private sealed record ReverseRequest(string? Reason, bool? Post = null, FundConsent? Consent = null);

    private sealed record SubmitRequest(FundConsent? Consent = null);

    private sealed record UpdateRequest(
        DateOnly Date, decimal Amount, Guid? AccountId, Guid? CategoryId, string? PaymentMethod, Guid? SourceSupplierId, string? SourceText,
        Guid? PayeeSupplierId, Guid? PayeeFamilyId, string? PayeeText, string? Reference, string? Notes,
        Guid? FromAccountId, Guid? ToAccountId, Guid? FundId = null, Guid? ToFundId = null);
}
