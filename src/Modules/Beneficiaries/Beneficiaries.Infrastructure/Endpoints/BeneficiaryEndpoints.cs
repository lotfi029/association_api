using Beneficiaries.Contracts;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Files;
using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using SharedKernel;

namespace Beneficiaries.Infrastructure.Endpoints;

/// <summary>split-sup-ben Phase 4/D-SPL-3, plan §6: new top-level routes replacing the old
/// <c>/api/inventory/beneficiaries</c>/<c>/api/inventory/needs</c> - methods, request/response
/// bodies and permission gates are byte-identical to Inventory's own original.</summary>
internal sealed class BeneficiaryEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder beneficiaries = app.MapGroup("/api/beneficiaries").WithTags("Beneficiaries");

        beneficiaries.MapGet("/", async (
            IQueryHandler<GetBeneficiariesQuery, IReadOnlyList<BeneficiarySummary>> handler, HttpContext http, CancellationToken ct,
            bool includeInactive = false, string? searchText = null, int? page = null, int? pageSize = null,
            Guid? caseTypeId = null, Guid? priorityId = null, string? sort = null,
            Guid? incomeStatusId = null, bool? hasOrphans = null, bool? hasDisabledMember = null, Guid? educationStatusId = null,
            Guid? mergedIntoId = null) =>
        {
            Result<IReadOnlyList<BeneficiarySummary>> result = await handler.HandleAsync(
                new GetBeneficiariesQuery(
                    includeInactive, searchText, page, pageSize, caseTypeId, priorityId, sort,
                    incomeStatusId, hasOrphans, hasDisabledMember, educationStatusId, mergedIntoId), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        beneficiaries.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetBeneficiaryQuery, BeneficiarySummary> handler, CancellationToken ct) =>
        {
            Result<BeneficiarySummary> result = await handler.HandleAsync(new GetBeneficiaryQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        beneficiaries.MapPost("/", async (
            CreateBeneficiaryCommand command, ICommandHandler<CreateBeneficiaryCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/beneficiaries/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Create);

        beneficiaries.MapPut("/{id:guid}", async (
            Guid id, UpdateBeneficiaryRequest request, ICommandHandler<UpdateBeneficiaryCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateBeneficiaryCommand(
                id, request.FullNameAr, request.Phone, request.SocialStatusId, request.DeclaredHouseholdSize, request.Address, request.Notes,
                request.CaseTypeIds ?? [], request.PriorityId, request.IncomeStatusId, request.MonthlyIncome, request.IncomeSources), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        beneficiaries.MapPut("/{id:guid}/active", async (
            Guid id, SetActiveRequest request, ICommandHandler<SetBeneficiaryActiveCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetBeneficiaryActiveCommand(id, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.ChangeStatus);

        // BS-A4: the command deletes the rows (inactive + unlinked only); the attachment files go after it committed.
        beneficiaries.MapDelete("/{id:guid}", async (
            Guid id, IFileStorage fileStorage, ILoggerFactory loggers,
            ICommandHandler<DeleteBeneficiaryCommand, IReadOnlyList<string>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<string>> result = await handler.HandleAsync(new DeleteBeneficiaryCommand(id), ct);
            if (result.IsFailure)
            {
                return result.ToProblem();
            }

            ILogger logger = loggers.CreateLogger<BeneficiaryEndpoints>();
            foreach (string path in result.Value!)
            {
                await BeneficiaryAttachmentEndpoints.DeleteFileAsync(fileStorage, logger, path);
            }

            return Results.NoContent();
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Delete);
    }

    /// <summary>FAM-A2 (plan §4.1): the family-level fields only - the national id and date of birth are the members'.</summary>
    private sealed record UpdateBeneficiaryRequest(
        string FullNameAr, string? Phone, Guid SocialStatusId, int? DeclaredHouseholdSize, string? Address, string? Notes,
        IReadOnlyList<Guid>? CaseTypeIds, Guid? PriorityId, Guid? IncomeStatusId, decimal? MonthlyIncome, string? IncomeSources);

    private sealed record SetActiveRequest(bool IsActive);
}
