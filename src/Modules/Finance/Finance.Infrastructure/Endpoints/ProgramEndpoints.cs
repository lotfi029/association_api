using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Finance.Contracts;
using Finance.Contracts.Programs;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Finance.Infrastructure.Endpoints;

/// <summary>
/// SE-1 (sponsor engine, phase 1): programs, their items, sponsor commitments and enrollments. Reads need
/// <c>Finance.Programs.View</c>; programs, items and commitments <c>Manage</c>; enrollments and shares <c>Enroll</c>. Every
/// program is fund-scoped (404 outside the caller's funds). Lists are a bare JSON array + <c>X-Total-Count</c> (RV6).
/// </summary>
internal sealed class ProgramEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/finance/programs").WithTags("Finance.Programs");

        g.MapGet("", async (HttpContext http, IQueryHandler<GetProgramsQuery, IReadOnlyList<ProgramSummary>> handler, CancellationToken ct,
            Guid? fundId = null, string? status = null, string? search = null) =>
            (await handler.HandleAsync(new GetProgramsQuery(fundId, status, search), ct)).Match(l => ListResults.Ok(l, http), e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.View);

        g.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetProgramQuery, ProgramDetail> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetProgramQuery(id), ct)).Match(Results.Ok, e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.View);

        g.MapGet("/{id:guid}/sponsors", async (HttpContext http, Guid id, IQueryHandler<GetProgramSponsorsQuery, IReadOnlyList<ProgramSponsorDto>> handler,
            CancellationToken ct) =>
            (await handler.HandleAsync(new GetProgramSponsorsQuery(id), ct)).Match(l => ListResults.Ok(l, http), e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.View);

        g.MapGet("/{id:guid}/enrollments", async (HttpContext http, Guid id, IQueryHandler<GetProgramEnrollmentsQuery, IReadOnlyList<EnrollmentDto>> handler,
            CancellationToken ct, string? status = null) =>
            (await handler.HandleAsync(new GetProgramEnrollmentsQuery(id, status), ct)).Match(l => ListResults.Ok(l, http), e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.View);

        g.MapGet("/{id:guid}/history", async (HttpContext http, Guid id, IQueryHandler<GetProgramHistoryQuery, IReadOnlyList<ProgramEventDto>> handler,
            CancellationToken ct) =>
            (await handler.HandleAsync(new GetProgramHistoryQuery(id), ct)).Match(l => ListResults.Ok(l, http), e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.View);

        g.MapPost("", async (CreateProgramCommand c, ICommandHandler<CreateProgramCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(c, ct)).Match(id => Results.Created($"/api/finance/programs/{id}", new { id }), e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.Manage);

        g.MapPut("/{id:guid}", async (Guid id, UpdateProgramCommand c, ICommandHandler<UpdateProgramCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(c with { Id = id }, ct)).Match(Results.NoContent, e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.Manage);

        g.MapPut("/{id:guid}/fund", async (Guid id, FundRequest r, ICommandHandler<ChangeProgramFundCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ChangeProgramFundCommand(id, r.FundId), ct)).Match(Results.NoContent, e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.Manage);

        g.MapPost("/{id:guid}/{action:regex(^(plan|activate|close)$)}", async (Guid id, string action, ReasonRequest? r,
            ICommandHandler<ProgramTransitionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ProgramTransitionCommand(id, action, r?.Reason), ct)).Match(Results.NoContent, e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.Manage);

        g.MapPost("/{id:guid}/items", async (Guid id, ItemRequest r, ICommandHandler<AddProgramItemCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new AddProgramItemCommand(id, r.ItemId, r.Price, r.WarehouseId), ct))
                .Match(x => Results.Created($"/api/finance/programs/{id}/items/{x}", new { id = x }), e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.Manage);

        g.MapPut("/{id:guid}/items/{itemRowId:guid}", async (Guid id, Guid itemRowId, ItemUpdateRequest r, ICommandHandler<UpdateProgramItemCommand> handler,
            CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateProgramItemCommand(id, itemRowId, r.Price, r.WarehouseId), ct)).Match(Results.NoContent, e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.Manage);

        g.MapDelete("/{id:guid}/items/{itemRowId:guid}", async (Guid id, Guid itemRowId, ICommandHandler<RemoveProgramItemCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new RemoveProgramItemCommand(id, itemRowId), ct)).Match(Results.NoContent, e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.Manage);

        g.MapPost("/{id:guid}/sponsors", async (Guid id, AddProgramSponsorCommand c, ICommandHandler<AddProgramSponsorCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(c with { ProgramId = id }, ct))
                .Match(x => Results.Created($"/api/finance/programs/{id}/sponsors/{x}", new { id = x }), e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.Manage);

        g.MapPut("/{id:guid}/sponsors/{sponsorId:guid}", async (Guid id, Guid sponsorId, AmendProgramSponsorCommand c,
            ICommandHandler<AmendProgramSponsorCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(c with { ProgramId = id, Id = sponsorId }, ct)).Match(Results.NoContent, e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.Manage);

        g.MapPost("/{id:guid}/sponsors/{sponsorId:guid}/{action:regex(^(pause|resume|end)$)}", async (Guid id, Guid sponsorId, string action,
            LastMonthRequest? r, ICommandHandler<ProgramSponsorActionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ProgramSponsorActionCommand(id, sponsorId, action, r?.LastMonth), ct)).Match(Results.NoContent, e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.Manage);

        g.MapPost("/{id:guid}/enrollments", async (Guid id, EnrollFamilyCommand c, ICommandHandler<EnrollFamilyCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(c with { ProgramId = id }, ct))
                .Match(x => Results.Created($"/api/finance/programs/{id}/enrollments/{x}", new { id = x }), e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.Enroll);

        g.MapPost("/{id:guid}/enrollments/{enrollmentId:guid}/{action:regex(^(activate|pause|resume)$)}", async (Guid id, Guid enrollmentId, string action,
            ICommandHandler<EnrollmentActionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new EnrollmentActionCommand(id, enrollmentId, action), ct)).Match(Results.NoContent, e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.Enroll);

        g.MapPost("/{id:guid}/enrollments/{enrollmentId:guid}/exit", async (Guid id, Guid enrollmentId, ExitRequest r,
            ICommandHandler<ExitEnrollmentCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ExitEnrollmentCommand(id, enrollmentId, r.Reason, r.Settlement), ct)).Match(Results.NoContent, e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.Enroll);

        g.MapPut("/{id:guid}/enrollments/{enrollmentId:guid}/shares", async (Guid id, Guid enrollmentId, SharesRequest r,
            ICommandHandler<SetEnrollmentSharesCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetEnrollmentSharesCommand(id, enrollmentId, r.Shares ?? []), ct)).Match(Results.NoContent, e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.Enroll);

        g.MapGet("/{id:guid}/entries", async (HttpContext http, Guid id, IQueryHandler<GetSupportEntriesQuery, IReadOnlyList<SupportEntryDto>> handler,
            CancellationToken ct, Guid? enrollmentId = null, string? status = null) =>
            (await handler.HandleAsync(new GetSupportEntriesQuery(id, enrollmentId, status), ct)).Match(l => ListResults.Ok(l, http), e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.View);

        g.MapPost("/{id:guid}/entries", async (Guid id, AddSupportEntryCommand c, ICommandHandler<AddSupportEntryCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(c with { ProgramId = id }, ct))
                .Match(x => Results.Created($"/api/finance/programs/{id}/entries/{x}", new { id = x }), e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.Enroll);

        g.MapPut("/{id:guid}/entries/{entryId:guid}", async (Guid id, Guid entryId, UpdateSupportEntryCommand c,
            ICommandHandler<UpdateSupportEntryCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(c with { ProgramId = id, Id = entryId }, ct)).Match(Results.NoContent, e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.Enroll);

        g.MapPost("/{id:guid}/entries/{entryId:guid}/{action:regex(^(pause|resume|end)$)}", async (Guid id, Guid entryId, string action,
            ICommandHandler<SupportEntryActionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SupportEntryActionCommand(id, entryId, action), ct)).Match(Results.NoContent, e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.Enroll);

        g.MapGet("/{id:guid}/due", async (Guid id, DateOnly from, DateOnly to, IQueryHandler<GetProgramDueQuery, ProgramDueList> handler,
            CancellationToken ct, bool listedOnly = false) =>
            (await handler.HandleAsync(new GetProgramDueQuery(id, from, to, listedOnly), ct)).Match(l => Results.Ok(l), e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.View);

        g.MapGet("/{id:guid}/enrollments/{enrollmentId:guid}/need-lines", async (Guid id, Guid enrollmentId,
            IQueryHandler<GetEnrollmentNeedLinesQuery, IReadOnlyList<ProgramNeedLineOption>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetEnrollmentNeedLinesQuery(id, enrollmentId), ct)).Match(l => Results.Ok(l), e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.Enroll);

        g.MapGet("/lookups/items", async (HttpContext http, IQueryHandler<GetProgramItemLookupQuery, IReadOnlyList<ProgramItemLookupItem>> handler,
            CancellationToken ct, string? search = null, [FromQuery] Guid[]? ids = null) =>
            (await handler.HandleAsync(new GetProgramItemLookupQuery(search, ids), ct)).Match(l => Results.Ok(l), e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.Manage);

        g.MapGet("/lookups/warehouses", async (IQueryHandler<GetProgramWarehouseLookupQuery, IReadOnlyList<ProgramWarehouseLookupItem>> handler,
            CancellationToken ct) =>
            (await handler.HandleAsync(new GetProgramWarehouseLookupQuery(), ct)).Match(l => Results.Ok(l), e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Programs.Manage);
    }

    private sealed record FundRequest(Guid FundId);

    private sealed record ReasonRequest(string? Reason);

    private sealed record ItemRequest(Guid ItemId, decimal? Price, Guid WarehouseId);

    private sealed record ItemUpdateRequest(decimal? Price, Guid WarehouseId);

    private sealed record LastMonthRequest(DateOnly? LastMonth);

    private sealed record ExitRequest(string Reason, string Settlement);

    private sealed record SharesRequest(IReadOnlyList<ShareInput>? Shares);
}
