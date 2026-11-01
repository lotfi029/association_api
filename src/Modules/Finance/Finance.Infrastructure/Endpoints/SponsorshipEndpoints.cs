using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Finance.Contracts;
using Finance.Contracts.Sponsorships;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Finance.Infrastructure.Endpoints;

/// <summary>Plan §3 "Sponsorships" plus O4's per-sponsor settings. A payment's approval is the ordinary
/// <c>POST /api/finance/transactions/{id}/approve</c>.</summary>
internal sealed class SponsorshipEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder finance = app.MapGroup("/api/finance").WithTags("Finance.Sponsorships");

        finance.MapGet("/sponsorships", async (
            IQueryHandler<GetSponsorshipsQuery, SponsorshipPage> handler, CancellationToken ct,
            string? status = null, Guid? sponsorId = null, Guid? familyId = null, bool overdueOnly = false, int page = 1, int size = 50,
            Guid? beneficiaryId = null) =>
            (await handler.HandleAsync(new GetSponsorshipsQuery(status, sponsorId, familyId, overdueOnly, page, size, beneficiaryId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.View);

        // BS-A5 (change #5): totals all-time by default (A7), ?from&to on the document date, ?fundId (404 out of scope - R10).
        finance.MapGet("/sponsorships/dashboard", async (
            IQueryHandler<GetSponsorshipDashboardQuery, SponsorshipDashboard> handler, CancellationToken ct,
            DateOnly? from = null, DateOnly? to = null, Guid? fundId = null) =>
            (await handler.HandleAsync(new GetSponsorshipDashboardQuery(from, to, fundId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.View);

        finance.MapGet("/sponsorships/{id:guid}", async (Guid id, IQueryHandler<GetSponsorshipQuery, SponsorshipDetail> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetSponsorshipQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.View);

        finance.MapPost("/sponsorships", async (CreateSponsorshipCommand command, ICommandHandler<CreateSponsorshipCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/finance/sponsorships/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.Manage);

        finance.MapPut("/sponsorships/{id:guid}", async (Guid id, SponsorshipRequest r, ICommandHandler<UpdateSponsorshipCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateSponsorshipCommand(
                id, r.SponsorSupplierId, r.FamilyId, r.FundId, r.CategoryId, r.Amount, r.Preset, r.IntervalUnit, r.IntervalCount,
                r.StartDate, r.EndDate, r.Purpose, r.Notes, r.BeneficiaryId), ct)).Match(Results.NoContent, x => x.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.Manage);

        finance.MapPost("/sponsorships/{id:guid}/activate", async (Guid id, ICommandHandler<ActivateSponsorshipCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ActivateSponsorshipCommand(id), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.Manage);

        finance.MapPost("/sponsorships/{id:guid}/amend", async (Guid id, AmendRequest r, ICommandHandler<AmendSponsorshipCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new AmendSponsorshipCommand(id, r.Amount, r.EffectiveDate, r.MakeOpenEnded), ct)).Match(Results.NoContent, x => x.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.Manage);

        finance.MapPost("/sponsorships/{id:guid}/suspend", async (Guid id, SuspendRequest r, ICommandHandler<SuspendSponsorshipCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SuspendSponsorshipCommand(id, r.FromDate), ct)).Match(Results.NoContent, x => x.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.Manage);

        finance.MapPost("/sponsorships/{id:guid}/resume", async (Guid id, ICommandHandler<ResumeSponsorshipCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ResumeSponsorshipCommand(id), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.Manage);

        finance.MapPost("/sponsorships/{id:guid}/cancel", async (Guid id, ReasonRequest r, ICommandHandler<CancelSponsorshipCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CancelSponsorshipCommand(id, r.Reason ?? string.Empty), ct)).Match(Results.NoContent, x => x.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.Manage);

        finance.MapPost("/sponsorships/{id:guid}/complete", async (Guid id, CompleteRequest r, ICommandHandler<CompleteSponsorshipCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CompleteSponsorshipCommand(id, r.Reason ?? string.Empty, r.WaiveRemaining), ct)).Match(Results.NoContent, x => x.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.Manage);

        finance.MapPost("/sponsorships/{id:guid}/payments", async (Guid id, PaymentRequest r, ICommandHandler<RecordSponsorshipPaymentCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new RecordSponsorshipPaymentCommand(id, r.Amount, r.Date, r.AccountId, r.PaymentMethod, r.Reference, r.Notes), ct))
                .Match(paymentId => Results.Created($"/api/finance/transactions/{paymentId}", new { id = paymentId }), x => x.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.RecordPayment);

        // FC A1 (F3): a family's sponsorships - canonical /families/{familyId}/..., the FAM route kept as an alias.
        foreach (string path in new[] { "/families/{familyId:guid}/sponsorships", "/beneficiaries/{familyId:guid}/sponsorships" })
        {
            finance.MapGet(path, async (
                Guid familyId, IQueryHandler<GetBeneficiarySponsorshipsQuery, IReadOnlyList<SponsorshipSummary>> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new GetBeneficiarySponsorshipsQuery(familyId), ct)).Match(Results.Ok, r => r.ToProblem()))
                .RequirePermission(FinancePermissions.Sponsorships.View);
        }

        finance.MapGet("/sponsors/{supplierId:guid}/sponsorships", async (
            Guid supplierId, IQueryHandler<GetSponsorSponsorshipsQuery, IReadOnlyList<SponsorshipSummary>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetSponsorSponsorshipsQuery(supplierId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.View);

        finance.MapGet("/sponsors/{supplierId:guid}/settings", async (
            Guid supplierId, IQueryHandler<GetSponsorSettingsQuery, SponsorSettingsItem> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetSponsorSettingsQuery(supplierId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.Manage);

        finance.MapPut("/sponsors/{supplierId:guid}/settings", async (
            Guid supplierId, SponsorSettingsRequest r, ICommandHandler<SetSponsorSettingsCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetSponsorSettingsCommand(supplierId, r.GraceDays), ct)).Match(Results.NoContent, x => x.ToProblem()))
            .RequirePermission(FinancePermissions.Sponsorships.Manage);
    }

    private sealed record SponsorshipRequest(
        Guid SponsorSupplierId, Guid FamilyId, Guid? FundId, Guid? CategoryId, decimal Amount, string Preset, string? IntervalUnit,
        int? IntervalCount, DateOnly StartDate, DateOnly? EndDate, string? Purpose, string? Notes, Guid? BeneficiaryId = null);

    /// <summary>BS-A5: no end date any more; <c>makeOpenEnded</c> (R4) removes a closed-ended sponsorship's end date.</summary>
    private sealed record AmendRequest(decimal Amount, DateOnly EffectiveDate, bool? MakeOpenEnded);

    private sealed record SuspendRequest(DateOnly FromDate);

    private sealed record ReasonRequest(string? Reason);

    private sealed record CompleteRequest(string? Reason, bool WaiveRemaining);

    private sealed record PaymentRequest(decimal Amount, DateOnly Date, Guid AccountId, string? PaymentMethod, string? Reference, string? Notes);

    private sealed record SponsorSettingsRequest(int GraceDays);
}
