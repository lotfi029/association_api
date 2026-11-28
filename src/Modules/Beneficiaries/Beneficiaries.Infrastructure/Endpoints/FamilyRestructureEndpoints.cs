using Beneficiaries.Contracts;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Beneficiaries.Infrastructure.Endpoints;

/// <summary>FAM-A4 (plan §4.3-4.5): the family restructure routes, gated <c>Inventory.Families.Restructure</c> -
/// change the head, move or split members, merge, and the merge blockers check; «سجل الأسرة» is a read
/// (<c>Inventory.Families.View</c>).</summary>
internal sealed class FamilyRestructureEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        // FC A1 (F3): canonical /api/families/{familyId}/..., with the FAM route /api/beneficiaries/{familyId}/... as an alias.
        foreach (string prefix in new[] { "/api/families" } /* FIX-B1: the /api/beneficiaries alias answers 410 */)
        {
            RouteGroupBuilder family = app.MapGroup(prefix + "/{familyId:guid}").WithTags("Families");

            family.MapPost("/head", async (
                Guid familyId, HeadRequest r, ICommandHandler<ChangeFamilyHeadCommand, IReadOnlyList<string>> handler, CancellationToken ct) =>
            {
                Result<IReadOnlyList<string>> result = await handler.HandleAsync(new ChangeFamilyHeadCommand(
                    familyId, r.NewHeadMemberId, r.OldHeadStatus ?? string.Empty, r.ReasonKind ?? string.Empty, r.ReasonText ?? string.Empty,
                    r.Relations ?? [], r.UpdateFamilyName ?? true, r.StatusDate), ct);

                // LR-FIX-1: 204 as before; 200 { warnings } when an old head who died or left still holds lent units.
                return result.Match(w => w.Count == 0 ? Results.NoContent() : Results.Ok(new { warnings = w }), x => x.ToProblem());
            }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Restructure);

            family.MapPost("/members/move", async (Guid familyId, MoveRequest r, ICommandHandler<MoveBeneficiariesCommand, MoveResult> handler, CancellationToken ct) =>
            {
                Result<MoveResult> result = await handler.HandleAsync(new MoveBeneficiariesCommand(
                    familyId, r.BeneficiaryIds ?? [], r.Target ?? new MoveTargetInput(null, null), r.Relations ?? [], r.SourceNewHeadId, r.SourceRelations,
                    r.ReasonKind ?? string.Empty, r.ReasonText ?? string.Empty), ct);
                return result.Match(Results.Ok, x => x.ToProblem());
            }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Restructure);

            family.MapPost("/merge", async (Guid familyId, MergeRequest r, ICommandHandler<MergeFamilyCommand> handler, CancellationToken ct) =>
            {
                Result result = await handler.HandleAsync(new MergeFamilyCommand(
                    familyId, r.IntoFamilyId, r.Relations ?? [], r.ReasonKind ?? string.Empty, r.ReasonText ?? string.Empty), ct);
                return result.Match(Results.NoContent, x => x.ToProblem());
            }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Restructure);

            family.MapGet("/restructure-blockers", async (
                Guid familyId, IQueryHandler<GetFamilyRestructureBlockersQuery, IReadOnlyList<FamilyRestructureBlocker>> handler, CancellationToken ct) =>
            {
                Result<IReadOnlyList<FamilyRestructureBlocker>> result = await handler.HandleAsync(new GetFamilyRestructureBlockersQuery(familyId), ct);
                return result.Match(Results.Ok, x => x.ToProblem());
            }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Restructure);

            // FC A1 (F2): the audit trail of the family (and of one person) under the canonical names.
            family.MapGet("/history", async (
                Guid familyId, IQueryHandler<GetFamilyHistoryQuery, IReadOnlyList<FamilyHistoryItem>> handler, CancellationToken ct) =>
            {
                Result<IReadOnlyList<FamilyHistoryItem>> result = await handler.HandleAsync(new GetFamilyHistoryQuery(familyId), ct);
                return result.Match(Results.Ok, r => r.ToProblem());
            }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

            family.MapGet("/beneficiaries/{beneficiaryId:guid}/history", async (
                Guid familyId, Guid beneficiaryId, IQueryHandler<GetFamilyHistoryQuery, IReadOnlyList<FamilyHistoryItem>> handler, CancellationToken ct) =>
            {
                Result<IReadOnlyList<FamilyHistoryItem>> result = await handler.HandleAsync(new GetFamilyHistoryQuery(familyId, beneficiaryId), ct);
                return result.Match(Results.Ok, r => r.ToProblem());
            }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

            family.MapGet("/events", async (
                Guid familyId, IQueryHandler<GetFamilyEventsQuery, IReadOnlyList<FamilyEventDto>> handler, CancellationToken ct) =>
            {
                Result<IReadOnlyList<FamilyEventDto>> result = await handler.HandleAsync(new GetFamilyEventsQuery(familyId), ct);
                return result.Match(Results.Ok, x => x.ToProblem());
            }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);
        }
    }

    /// <summary>Plan §4.3: <c>updateFamilyName</c> defaults to true (the dialog's tick is on by default).</summary>
    private sealed record HeadRequest(
        Guid NewHeadMemberId, string? OldHeadStatus, string? ReasonKind, string? ReasonText, IReadOnlyList<RelationInput>? Relations,
        bool? UpdateFamilyName, DateOnly? StatusDate);

    private sealed record MoveRequest(
        IReadOnlyList<Guid>? BeneficiaryIds, MoveTargetInput? Target, IReadOnlyList<RelationInput>? Relations, Guid? SourceNewHeadId,
        IReadOnlyList<RelationInput>? SourceRelations, string? ReasonKind, string? ReasonText);

    private sealed record MergeRequest(Guid IntoFamilyId, IReadOnlyList<RelationInput>? Relations, string? ReasonKind, string? ReasonText);
}
