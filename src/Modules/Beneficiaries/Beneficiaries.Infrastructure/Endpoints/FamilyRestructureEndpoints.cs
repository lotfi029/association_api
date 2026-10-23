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

/// <summary>FAM-A4 (plan §4.3-4.5): the family restructure routes, gated <c>Inventory.Beneficiaries.Restructure</c> -
/// change the head, move or split members, merge, and the merge blockers check; «سجل الأسرة» is a read
/// (<c>Inventory.Beneficiaries.View</c>).</summary>
internal sealed class FamilyRestructureEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder family = app.MapGroup("/api/beneficiaries/{familyId:guid}").WithTags("Beneficiaries");

        family.MapPost("/head", async (Guid familyId, HeadRequest r, ICommandHandler<ChangeFamilyHeadCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ChangeFamilyHeadCommand(
                familyId, r.NewHeadMemberId, r.OldHeadStatus ?? string.Empty, r.ReasonKind ?? string.Empty, r.ReasonText ?? string.Empty,
                r.Relations ?? [], r.UpdateFamilyName ?? true, r.StatusDate), ct);
            return result.Match(Results.NoContent, x => x.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Restructure);

        family.MapPost("/members/move", async (Guid familyId, MoveRequest r, ICommandHandler<MoveFamilyMembersCommand, MoveResult> handler, CancellationToken ct) =>
        {
            Result<MoveResult> result = await handler.HandleAsync(new MoveFamilyMembersCommand(
                familyId, r.MemberIds ?? [], r.Target ?? new MoveTargetInput(null, null), r.Relations ?? [], r.SourceNewHeadId, r.SourceRelations,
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

        family.MapGet("/events", async (
            Guid familyId, IQueryHandler<GetFamilyEventsQuery, IReadOnlyList<FamilyEventDto>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<FamilyEventDto>> result = await handler.HandleAsync(new GetFamilyEventsQuery(familyId), ct);
            return result.Match(Results.Ok, x => x.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);
    }

    /// <summary>Plan §4.3: <c>updateFamilyName</c> defaults to true (the dialog's tick is on by default).</summary>
    private sealed record HeadRequest(
        Guid NewHeadMemberId, string? OldHeadStatus, string? ReasonKind, string? ReasonText, IReadOnlyList<RelationInput>? Relations,
        bool? UpdateFamilyName, DateOnly? StatusDate);

    private sealed record MoveRequest(
        IReadOnlyList<Guid>? MemberIds, MoveTargetInput? Target, IReadOnlyList<RelationInput>? Relations, Guid? SourceNewHeadId,
        IReadOnlyList<RelationInput>? SourceRelations, string? ReasonKind, string? ReasonText);

    private sealed record MergeRequest(Guid IntoFamilyId, IReadOnlyList<RelationInput>? Relations, string? ReasonKind, string? ReasonText);
}
