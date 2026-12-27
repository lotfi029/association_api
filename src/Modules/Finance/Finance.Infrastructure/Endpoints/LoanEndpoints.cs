using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Csv;
using BuildingBlocks.Web.Files;
using BuildingBlocks.Web.Results;
using Finance.Contracts;
using Finance.Contracts.Loans;
using Finance.Contracts.Transactions;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using SharedKernel;

namespace Finance.Infrastructure.Endpoints;

/// <summary>Rev. 2 L3+: the loan lifecycle under <c>/api/finance/loans</c>. Register, edit, cancel and the payout request
/// need <c>Finance.Loans.Manage</c>; «تفعيل» Manage or Setup; the opening loans (R2-FIX-1) <c>Finance.Loans.Setup</c>.
/// Approvals were removed (2026-12-10): the payout (unless asked for as a Draft, association_docs#154) and a collection post
/// at once; <c>/approve</c> and the pending reads answer 410. Fund scope (404) and the loan's state (409) are the handlers' job.</summary>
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

        loans.MapPost("/{id:guid}/activate", async (Guid id, ICommandHandler<ApproveConcurrentLoanCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ApproveConcurrentLoanCommand(id), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequireAnyPermission(FinancePermissions.Loans.Manage, FinancePermissions.Loans.Setup);

        ApprovalGone.Map(loans, "/{id:guid}/approve", "POST /api/finance/loans/{id}/activate");

        loans.MapPost("/{id:guid}/cancel", async (Guid id, ReasonRequest request, ICommandHandler<CancelLoanCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CancelLoanCommand(id, request.Reason), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Manage);

        loans.MapPost("/{id:guid}/payout", async (Guid id, PayoutRequest request, ICommandHandler<RequestLoanPayoutCommand, LoanDocumentResult> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new RequestLoanPayoutCommand(id, request.AccountId, request.Date, request.Method, request.Reference, request.AsDraft, request.Consent), ct))
                .Match(r => Results.Created($"/api/finance/transactions/{r.TransactionId}", r), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Manage);

        // association_docs#154: posts the payout that waits as a Draft - for who may pay out, not only a Transactions.Submit holder.
        loans.MapPost("/{id:guid}/payout/post", async (Guid id, PostPayoutRequest? request, ICommandHandler<PostLoanPayoutCommand, LoanDocumentResult> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new PostLoanPayoutCommand(id, request?.AccountId, request?.Consent), ct))
                .Match(r => Results.Created($"/api/finance/transactions/{r.TransactionId}", r), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Manage);

        // ---------------- association_docs#140: «إعفاء» in one step ----------------
        // It took two permissions before: WriteOff asked, Manage posted. One step needs both, so nobody gains it.
        loans.MapPost("/{id:guid}/write-off", async (
                Guid id, [FromForm] string reason, IFormFile? file, IOptions<FileStorageOptions> fileOptions,
                ICommandHandler<WriteOffLoanCommand, Guid> handler, CancellationToken ct) =>
            {
                byte[]? content = null;
                if (file is not null)
                {
                    content = await BoundedStreamReader.ReadAsync(file.OpenReadStream(), fileOptions.Value.MaxUploadBytes, ct);
                    if (content is null)
                    {
                        return Result.Failure(TransactionErrors.AttachmentTooLarge).ToProblem();
                    }
                }

                return (await handler.HandleAsync(new WriteOffLoanCommand(id, reason, content, file?.FileName), ct))
                    .Match(writeOffId => Results.Created($"/api/finance/loans/{id}", new { id = writeOffId }), r => r.ToProblem());
            })
            .RequirePermission(FinancePermissions.Loans.WriteOff)
            .RequirePermission(FinancePermissions.Loans.Manage)
            .DisableAntiforgery();

        // The reversal keeps exactly who could do it before: an entry writer asked, Manage posted.
        loans.MapPost("/{id:guid}/write-offs/{writeOffId:guid}/reverse", async (
                Guid id, Guid writeOffId, ReasonRequest request, ICommandHandler<ReverseLoanWriteOffCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ReverseLoanWriteOffCommand(id, writeOffId, request.Reason), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Manage)
            .RequireAnyPermission(FinancePermissions.Entries.Create, FinancePermissions.Entries.Free);

        loans.MapGet("/{id:guid}/write-offs/{writeOffId:guid}/attachment", async (
                Guid id, Guid writeOffId, IQueryHandler<GetLoanWriteOffAttachmentQuery, LoanWriteOffAttachmentFile> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetLoanWriteOffAttachmentQuery(id, writeOffId), ct))
                .Match(f => Results.File(f.FullPath, f.ContentType, f.FileName), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.View);

        // ---------------- R2-FIX-1 (I-1): opening loans «قرض قائم» (Loans.Setup) ----------------
        loans.MapPost("/opening", async (RegisterOpeningLoanCommand command, ICommandHandler<RegisterOpeningLoanCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/finance/loans/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Setup);

        loans.MapPut("/{id:guid}/opening", async (Guid id, OpeningRequest request, ICommandHandler<UpdateOpeningLoanCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateOpeningLoanCommand(
                id, request.ProjectId, request.RegistrationDate, request.ExecutionDateOverride, request.Guarantor, request.Notes,
                request.CollectedToDate, request.AsOfDate), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Setup);

        // ---------------- R2-FIX-1 (A-3): «التحصيلات»; the pending reads (A-2) are gone with the approvals ----------------
        ApprovalGone.MapGet(loans, "/pending", "GET /api/finance/loans?status=Draft");
        ApprovalGone.MapGet(loans, "/pending/count", "GET /api/finance/loans?status=Draft");

        loans.MapGet("/collections", async (HttpContext http, IQueryHandler<GetLoanCollectionsQuery, LoanCollectionPage> handler, CancellationToken ct,
                DateOnly? from = null, DateOnly? to = null, string? status = null, bool? needsReview = null, Guid? centerId = null, Guid? villageId = null,
                string? search = null, int page = 1, int pageSize = 20) =>
            (await handler.HandleAsync(new GetLoanCollectionsQuery(from, to, status, needsReview, centerId, villageId, search, page, pageSize), ct))
                .Match(p =>
                {
                    http.Response.Headers["X-Total-Count"] = p.TotalCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    return Results.Ok(p);
                }, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.View);

        // ---------------- L4: reads, collections, contacts, dashboard, fund summary ----------------
        loans.MapGet("/", async (HttpContext http, ICurrentUser user, IQueryHandler<GetLoansQuery, IReadOnlyList<LoanListItem>> handler, CancellationToken ct,
                Guid? centerId = null, Guid? villageId = null, Guid? projectId = null, Guid? productId = null, Guid? borrowerId = null, string? status = null,
                string? lifecycle = null, string? search = null, int? page = null, int? pageSize = null, string? format = null, bool? createdByMe = null) =>
            await FinanceReportEndpoints.Respond(user, format,
                export => handler.HandleAsync(new GetLoansQuery(centerId, villageId, projectId, productId, borrowerId, status, lifecycle, search, page, pageSize, export, createdByMe), ct),
                LoanCsv.List, _ => "loans.csv", list => ListResults.WriteTotal(list, http)))
            .RequirePermission(FinancePermissions.Loans.View);

        loans.MapGet("/dashboard", async (IQueryHandler<GetLoanDashboardQuery, LoanDashboard> handler, CancellationToken ct, Guid? centerId = null, Guid? villageId = null) =>
            (await handler.HandleAsync(new GetLoanDashboardQuery(centerId, villageId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.View);

        // LOAN-DELIVERY (review §2.1): no access vs. no account yet, and what a payout could draw.
        loans.MapGet("/readiness", async (IQueryHandler<GetLoanReadinessQuery, LoanReadiness> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetLoanReadinessQuery(), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.View);

        loans.MapGet("/fund-summary", async (IQueryHandler<GetLoanFundSummaryQuery, LoanFundSummary> handler, CancellationToken ct,
                DateOnly? from = null, DateOnly? to = null, Guid? accountId = null) =>
            (await handler.HandleAsync(new GetLoanFundSummaryQuery(from, to, accountId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.View);

        loans.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetLoanQuery, LoanDetail> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetLoanQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.View);

        loans.MapGet("/{id:guid}/statement", async (Guid id, IQueryHandler<GetLoanQuery, LoanDetail> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetLoanQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.View);

        loans.MapGet("/{id:guid}/collections/preview", async (Guid id, IQueryHandler<PreviewLoanCollectionQuery, LoanCollectionPreview> handler, CancellationToken ct,
                decimal amount = 0, DateOnly? date = null) =>
            (await handler.HandleAsync(new PreviewLoanCollectionQuery(id, amount, date), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Collect);

        loans.MapPost("/{id:guid}/collections", async (Guid id, CollectionRequest request, ICommandHandler<RecordLoanCollectionCommand, LoanCollectionResult> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new RecordLoanCollectionCommand(id, request.Date, request.Amount, request.AccountId, request.Method, request.Notes), ct))
                .Match(r => Results.Created($"/api/finance/transactions/{r.TransactionId}", r), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Collect);

        loans.MapPost("/collections/{transactionId:guid}/review", async (Guid transactionId, ICommandHandler<ReviewLoanCollectionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ReviewLoanCollectionCommand(transactionId), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Manage);

        loans.MapPost("/{id:guid}/contacts", async (Guid id, ContactRequest request, ICommandHandler<AddLoanContactCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new AddLoanContactCommand(id, request.Reason, request.Outcome, request.FollowUpOn, request.Note), ct))
                .Match(cid => Results.Created($"/api/finance/loans/{id}/contacts", new { id = cid }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Collect);

        loans.MapGet("/{id:guid}/contacts", async (Guid id, IQueryHandler<GetLoanContactsQuery, IReadOnlyList<LoanContactItem>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetLoanContactsQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.View);
    }

    private sealed record CollectionRequest(DateOnly Date, decimal Amount, Guid AccountId, string? Method, string? Notes);

    private sealed record ContactRequest(string Reason, string Outcome, DateOnly? FollowUpOn, string? Note);

    private sealed record LoanRequest(Guid ProjectId, DateOnly RegistrationDate, DateOnly? ExecutionDateOverride, GuarantorInput? Guarantor, string? Notes);

    private sealed record ReasonRequest(string Reason);

    private sealed record OpeningRequest(
        Guid ProjectId, DateOnly RegistrationDate, DateOnly? ExecutionDateOverride, GuarantorInput? Guarantor, string? Notes,
        decimal CollectedToDate, DateOnly AsOfDate);

    private sealed record PostPayoutRequest(Guid? AccountId, FundConsent? Consent = null);

    private sealed record PayoutRequest(Guid? AccountId, DateOnly? Date, string? Method, string? Reference, bool AsDraft = false, FundConsent? Consent = null);
}

/// <summary>The loan sheet as CSV (SR-5.8): every column, Arabic headers, enum values through <see cref="FinanceEnumLabels"/>,
/// cells through <see cref="CsvFormat"/> (the formula guard).</summary>
internal static class LoanCsv
{
    public static string List(IReadOnlyList<LoanListItem> rows)
    {
        var lines = new List<string>
        {
            CsvFormat.Row("رقم القرض", "المستفيد", "الرقم القومي", "الهاتف", "المركز", "القرية", "المشروع", "نوع التمويل", "قيمة التمويل",
                "نسبة الخصم", "صافي المستحق", "عدد الأقساط", "القسط", "القسط الأخير", "تاريخ التسجيل", "تاريخ التنفيذ", "المدفوع (عدد)",
                "المتبقي (عدد)", "المحصل", "المتبقي", "نسبة السداد", "مستحق حتى اليوم", "متأخر", "مطلوب هذا الشهر", "مبلغ هذا الشهر",
                "مدفوع هذا الشهر", "أول قسط غير مدفوع", "آخر قسط", "الحالة", "حالة القرض", "الضامن", "الرقم القومي للضامن", "هاتف الضامن"),
        };
        foreach (LoanListItem r in rows)
        {
            LoanFiguresDto f = r.Figures;
            lines.Add(CsvFormat.Row(
                r.Number, r.BorrowerName, r.NationalId, r.Phone, r.CenterNameAr, r.VillageNameAr, r.ProjectNameAr, r.ProductNameAr, r.Amount,
                r.DiscountRate, r.NetDue, r.InstallmentCount, r.InstallmentAmount, r.LastInstallmentAmount, r.RegistrationDate, r.ExecutionDate,
                f.PaidCount, f.RemainingCount, f.Collected, f.Remaining, f.PaymentRatio, f.DueToDate, f.Late, f.RequiredThisMonth, f.AmountThisMonth,
                f.PaidThisMonth, f.FirstUnpaid, f.LastInstallmentDate, FinanceEnumLabels.Ar<LoanDisplayStatus>(f.DisplayStatus),
                FinanceEnumLabels.Ar<LoanStatus>(r.Status), r.GuarantorName, r.GuarantorNationalId, r.GuarantorPhone));
        }

        return string.Join(Environment.NewLine, lines) + Environment.NewLine;
    }
}
