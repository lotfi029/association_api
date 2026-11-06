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

/// <summary>FAM-A2 (plan §4.2): a family's members under <c>/api/beneficiaries/{familyId}/members</c>. Reads are gated
/// <c>Inventory.Families.View</c>, writes <c>Inventory.Families.Update</c> (the delete <c>Inventory.Families.Delete</c>, FAM-A5/F3); the health fields additionally need
/// <c>Inventory.Families.Members.Health</c> (checked in the handlers - absent on read, ignored on write).</summary>
internal sealed class BeneficiaryEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        // FC A1 (F3): the people of a family - canonical under /api/families/{familyId}/beneficiaries, and the FAM route
        // /api/beneficiaries/{familyId}/members kept as an alias for one release (same handlers, same gates).
        Map(app.MapGroup("/api/families/{familyId:guid}/beneficiaries").WithTags("Beneficiaries"), "beneficiaries");
        Map(app.MapGroup("/api/beneficiaries/{familyId:guid}/members").WithTags("Beneficiaries (alias)"), "members");
    }

    private static void Map(RouteGroupBuilder members, string segment)
    {
        members.MapGet("/", async (
            Guid familyId, IQueryHandler<GetBeneficiariesQuery, IReadOnlyList<BeneficiaryDto>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<BeneficiaryDto>> result = await handler.HandleAsync(new GetBeneficiariesQuery(familyId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        members.MapGet("/{memberId:guid}", async (
            Guid familyId, Guid memberId, IQueryHandler<GetBeneficiaryQuery, BeneficiaryDto> handler, CancellationToken ct) =>
        {
            Result<BeneficiaryDto> result = await handler.HandleAsync(new GetBeneficiaryQuery(familyId, memberId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        members.MapPost("/", async (
            Guid familyId, BeneficiaryInput member, ICommandHandler<AddBeneficiaryCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(new AddBeneficiaryCommand(familyId, member), ct);
            return result.Match(id => Results.Created($"/api/families/{familyId}/beneficiaries/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        members.MapPut("/{memberId:guid}", async (
            Guid familyId, Guid memberId, BeneficiaryInput member, ICommandHandler<UpdateBeneficiaryCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateBeneficiaryCommand(familyId, memberId, member), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        members.MapPost("/{memberId:guid}/status", async (
            Guid familyId, Guid memberId, MemberStatusRequest request, ICommandHandler<ChangeBeneficiaryStatusCommand, IReadOnlyList<string>> handler,
            CancellationToken ct) =>
        {
            Result<IReadOnlyList<string>> result = await handler.HandleAsync(
                new ChangeBeneficiaryStatusCommand(familyId, memberId, request.Status, request.Date, request.Reason ?? string.Empty, request.ReasonKind), ct);

            // LR (R1): 204 as before; 200 { warnings } when the person still holds lent units (a death is never blocked).
            return result.Match(w => w.Count == 0 ? Results.NoContent() : Results.Ok(new { warnings = w }), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        // FC A1 (ERD rule 12): the person's own waiting flag (set only on a user's request).
        members.MapPost("/{memberId:guid}/waiting", async (
            Guid familyId, Guid memberId, WaitingRequest request, ICommandHandler<SetBeneficiaryWaitingCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetBeneficiaryWaitingCommand(familyId, memberId, request.IsWaiting, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        // FAM-A3 (plan §4.2): a data-entry mistake only - a non-head that nothing names. FAM-A5 (F3): a hard delete (the
        // BR-007 exception), so it takes the family delete's gate, Inventory.Beneficiaries.Delete (Admin only).
        members.MapDelete("/{memberId:guid}", async (
            Guid familyId, Guid memberId, ICommandHandler<DeleteBeneficiaryCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new DeleteBeneficiaryCommand(familyId, memberId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Delete);
        _ = segment;
    }

    private sealed record MemberStatusRequest(string Status, DateOnly? Date, string? Reason, string? ReasonKind);
}
