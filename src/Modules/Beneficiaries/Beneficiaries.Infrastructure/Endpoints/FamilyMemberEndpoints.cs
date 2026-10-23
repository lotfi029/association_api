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
/// <c>Inventory.Beneficiaries.View</c>, writes <c>Inventory.Beneficiaries.Update</c> (the delete <c>Inventory.Beneficiaries.Delete</c>, FAM-A5/F3); the health fields additionally need
/// <c>Inventory.Beneficiaries.Members.Health</c> (checked in the handlers - absent on read, ignored on write).</summary>
internal sealed class FamilyMemberEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder members = app.MapGroup("/api/beneficiaries/{familyId:guid}/members").WithTags("Beneficiaries");

        members.MapGet("/", async (
            Guid familyId, IQueryHandler<GetFamilyMembersQuery, IReadOnlyList<FamilyMemberDto>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<FamilyMemberDto>> result = await handler.HandleAsync(new GetFamilyMembersQuery(familyId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        members.MapPost("/", async (
            Guid familyId, FamilyMemberInput member, ICommandHandler<AddFamilyMemberCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(new AddFamilyMemberCommand(familyId, member), ct);
            return result.Match(id => Results.Created($"/api/beneficiaries/{familyId}/members/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        members.MapPut("/{memberId:guid}", async (
            Guid familyId, Guid memberId, FamilyMemberInput member, ICommandHandler<UpdateFamilyMemberCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateFamilyMemberCommand(familyId, memberId, member), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        members.MapPost("/{memberId:guid}/status", async (
            Guid familyId, Guid memberId, MemberStatusRequest request, ICommandHandler<ChangeFamilyMemberStatusCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(
                new ChangeFamilyMemberStatusCommand(familyId, memberId, request.Status, request.Date, request.Reason ?? string.Empty, request.ReasonKind), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        // FAM-A3 (plan §4.2): a data-entry mistake only - a non-head that nothing names. FAM-A5 (F3): a hard delete (the
        // BR-007 exception), so it takes the family delete's gate, Inventory.Beneficiaries.Delete (Admin only).
        members.MapDelete("/{memberId:guid}", async (
            Guid familyId, Guid memberId, ICommandHandler<DeleteFamilyMemberCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new DeleteFamilyMemberCommand(familyId, memberId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Delete);
    }

    private sealed record MemberStatusRequest(string Status, DateOnly? Date, string? Reason, string? ReasonKind);
}
