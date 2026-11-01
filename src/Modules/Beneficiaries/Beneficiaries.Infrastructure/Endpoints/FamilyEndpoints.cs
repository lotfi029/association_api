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

/// <summary>
/// FC A1: the family routes. <c>/api/families</c> is canonical (review F3). <c>/api/beneficiaries</c> stays for ONE release
/// as a family-only ALIAS for the FAM-era web: the same handlers and gates, with the FAM JSON shape on the family GET/PUT/POST
/// (<c>fullNameAr</c>, <c>beneficiaryNumber</c>, the head's social status as <c>socialStatusId</c>) so an old web keeps
/// reading and saving a family. Permission codes are unchanged (<c>Inventory.Beneficiaries.*</c>).
/// </summary>
internal sealed class FamilyEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder families = app.MapGroup("/api/families").WithTags("Families");
        RouteGroupBuilder legacy = app.MapGroup("/api/beneficiaries").WithTags("Families (alias)");

        families.MapGet("/", async (
            IQueryHandler<GetFamiliesQuery, IReadOnlyList<FamilySummary>> handler, HttpContext http, CancellationToken ct,
            bool includeInactive = false, string? searchText = null, int? page = null, int? pageSize = null,
            Guid? caseTypeId = null, Guid? priorityId = null, string? sort = null,
            Guid? incomeStatusId = null, bool? hasOrphans = null, bool? hasDisabledMember = null, Guid? educationStatusId = null,
            Guid? mergedIntoId = null, string? status = null, bool? missingIdentity = null,
            Guid? governorateId = null, Guid? centerId = null, Guid? villageId = null, bool? noStandardAddress = null,
            decimal? netIncomeMin = null, decimal? netIncomeMax = null, decimal? incomePerCapitaMin = null, decimal? incomePerCapitaMax = null,
            string? researcherOpinion = null, Guid? needRootId = null, Guid? needCategoryId = null, bool? hasOpenNeeds = null,
            bool? hasWaitingLines = null, bool? hasOpenMarriageNeed = null) =>
        {
            Result<IReadOnlyList<FamilySummary>> result = await handler.HandleAsync(
                new GetFamiliesQuery(
                    includeInactive, searchText, page, pageSize, caseTypeId, priorityId, sort,
                    incomeStatusId, hasOrphans, hasDisabledMember, educationStatusId, mergedIntoId, status, missingIdentity,
                    governorateId, centerId, villageId, noStandardAddress, netIncomeMin, netIncomeMax, incomePerCapitaMin,
                    incomePerCapitaMax, researcherOpinion, needRootId, needCategoryId, hasOpenNeeds, hasWaitingLines, hasOpenMarriageNeed), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        legacy.MapGet("/", async (
            IQueryHandler<GetFamiliesQuery, IReadOnlyList<FamilySummary>> handler, HttpContext http, CancellationToken ct,
            bool includeInactive = false, string? searchText = null, int? page = null, int? pageSize = null,
            Guid? caseTypeId = null, Guid? priorityId = null, string? sort = null,
            Guid? incomeStatusId = null, bool? hasOrphans = null, bool? hasDisabledMember = null, Guid? educationStatusId = null,
            Guid? mergedIntoId = null) =>
        {
            Result<IReadOnlyList<FamilySummary>> result = await handler.HandleAsync(
                new GetFamiliesQuery(
                    includeInactive, searchText, page, pageSize, caseTypeId, priorityId, sort,
                    incomeStatusId, hasOrphans, hasDisabledMember, educationStatusId, mergedIntoId), ct);
            return result.Match(
                list => ListResults.Ok(
                    new BuildingBlocks.Pagination.PagedList<LegacyFamily>(
                        [.. list.Select(LegacyFamily.From)], list is BuildingBlocks.Pagination.ITotalCount t ? t.TotalCount : list.Count),
                    http),
                r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        families.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetFamilyQuery, FamilySummary> handler, CancellationToken ct) =>
        {
            Result<FamilySummary> result = await handler.HandleAsync(new GetFamilyQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        legacy.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetFamilyQuery, FamilySummary> handler, CancellationToken ct) =>
        {
            Result<FamilySummary> result = await handler.HandleAsync(new GetFamilyQuery(id), ct);
            return result.Match(f => Results.Ok(LegacyFamily.From(f)), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.View);

        // FC A1 (ERD rule 1): the family and its head in one request, one transaction.
        families.MapPost("/", async (
            RegisterFamilyRequest request, ICommandHandler<CreateFamilyCommand, Guid> handler, CancellationToken ct) =>
        {
            FamilyInput f = request.Family ?? new FamilyInput(string.Empty, null, null, null, null, [], null, null, null, null);
            Result<Guid> result = await handler.HandleAsync(new CreateFamilyCommand(
                f.NameAr, f.Phone, f.DeclaredHouseholdSize, f.Address, f.Notes, f.CaseTypeIds ?? [], f.PriorityId, f.IncomeStatusId,
                f.MonthlyIncome, f.IncomeSources, request.Head!, request.Beneficiaries,
                f.GovernorateId, f.CenterId, f.VillageId, f.BenefitsFromFoodBank, f.HasRationCard, RequireGovernorate: true), ct);
            return result.Match(id => Results.Created($"/api/families/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Create);

        legacy.MapPost("/", async (
            LegacyCreateRequest request, ICommandHandler<CreateFamilyCommand, Guid> handler, CancellationToken ct) =>
        {
            BeneficiaryInput? head = request.Head is null ? null : request.Head with { SocialStatusId = request.Head.SocialStatusId ?? request.SocialStatusId };
            Result<Guid> result = await handler.HandleAsync(new CreateFamilyCommand(
                request.FullNameAr, request.Phone, request.DeclaredHouseholdSize, request.Address, request.Notes, request.CaseTypeIds ?? [],
                request.PriorityId, request.IncomeStatusId, request.MonthlyIncome, request.IncomeSources, head!, request.Members), ct);
            return result.Match(id => Results.Created($"/api/families/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Create);

        families.MapPut("/{id:guid}", async (
            Guid id, FamilyInput f, ICommandHandler<UpdateFamilyCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateFamilyCommand(
                id, f.NameAr, f.Phone, f.DeclaredHouseholdSize, f.Address, f.Notes, f.CaseTypeIds ?? [], f.PriorityId,
                f.IncomeStatusId, f.MonthlyIncome, f.IncomeSources, null,
                f.GovernorateId, f.CenterId, f.VillageId, f.BenefitsFromFoodBank, f.HasRationCard), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        // The alias PUT: the FAM body; its socialStatusId now belongs to the head (decision S1) and is applied there.
        legacy.MapPut("/{id:guid}", async (
            Guid id, LegacyUpdateRequest r, ICommandHandler<UpdateFamilyCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateFamilyCommand(
                id, r.FullNameAr, r.Phone, r.DeclaredHouseholdSize, r.Address, r.Notes, r.CaseTypeIds ?? [], r.PriorityId,
                r.IncomeStatusId, r.MonthlyIncome, r.IncomeSources, r.SocialStatusId, KeepCaseData: true), ct);
            return result.Match(Results.NoContent, p => p.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Update);

        families.MapPost("/{id:guid}/status", async (
            Guid id, FamilyStatusRequest request, ICommandHandler<ChangeFamilyStatusCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ChangeFamilyStatusCommand(id, request.Status, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(BeneficiariesPermissions.Beneficiaries.ChangeStatus);

        foreach (RouteGroupBuilder group in new[] { families, legacy })
        {
            group.MapPut("/{id:guid}/active", async (
                Guid id, SetActiveRequest request, ICommandHandler<SetFamilyActiveCommand> handler, CancellationToken ct) =>
            {
                Result result = await handler.HandleAsync(new SetFamilyActiveCommand(id, request.IsActive), ct);
                return result.Match(Results.NoContent, r => r.ToProblem());
            }).RequirePermission(BeneficiariesPermissions.Beneficiaries.ChangeStatus);

            // BS-A4: the command deletes the rows (inactive + unlinked only); the attachment files go after it committed.
            group.MapDelete("/{id:guid}", async (
                Guid id, IFileStorage fileStorage, ILoggerFactory loggers,
                ICommandHandler<DeleteFamilyCommand, IReadOnlyList<string>> handler, CancellationToken ct) =>
            {
                Result<IReadOnlyList<string>> result = await handler.HandleAsync(new DeleteFamilyCommand(id), ct);
                if (result.IsFailure)
                {
                    return result.ToProblem();
                }

                ILogger logger = loggers.CreateLogger<FamilyEndpoints>();
                foreach (string path in result.Value!)
                {
                    await AttachmentEndpoints.DeleteFileAsync(fileStorage, logger, path);
                }

                return Results.NoContent();
            }).RequirePermission(BeneficiariesPermissions.Beneficiaries.Delete);
        }
    }

    private sealed record SetActiveRequest(bool IsActive);

    /// <summary>The FAM create body (alias only): the family's social status goes to the head.</summary>
    private sealed record LegacyCreateRequest(
        string FullNameAr, string? Phone, Guid? SocialStatusId, int? DeclaredHouseholdSize, string? Address, string? Notes,
        IReadOnlyList<Guid>? CaseTypeIds, Guid? PriorityId, Guid? IncomeStatusId, decimal? MonthlyIncome, string? IncomeSources,
        BeneficiaryInput? Head, IReadOnlyList<BeneficiaryInput>? Members);

    /// <summary>The FAM update body (alias only).</summary>
    private sealed record LegacyUpdateRequest(
        string FullNameAr, string? Phone, Guid? SocialStatusId, int? DeclaredHouseholdSize, string? Address, string? Notes,
        IReadOnlyList<Guid>? CaseTypeIds, Guid? PriorityId, Guid? IncomeStatusId, decimal? MonthlyIncome, string? IncomeSources);
}

/// <summary>FC A1 (F3): the FAM-era family JSON, produced from the new <see cref="FamilySummary"/> for the alias routes only.
/// <c>socialStatusId</c> is the head's (S1); <c>head.memberId</c>/<c>memberNumber</c> are the head person's id and number.</summary>
internal sealed record LegacyFamily(
    Guid Id, string BeneficiaryNumber, string FullNameAr, string? Phone, Guid? SocialStatusId, int? DeclaredHouseholdSize,
    string? Address, string? Notes, bool IsActive, DateOnly RegisteredOn, IReadOnlyList<CaseTypeRef> CaseTypes, PriorityRef? Priority,
    LegacyHead? Head, int MembersCount, IncomeStatusRef? IncomeStatus, decimal? MonthlyIncome, string? IncomeSources,
    MergedIntoRef? MergedInto, bool HasOrphans,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? HasDisabledMember,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] MatchedBeneficiaryRef? MatchedMember)
{
    public static LegacyFamily From(FamilySummary f) => new(
        f.Id, f.FamilyNumber, f.NameAr, f.Phone, f.Head?.SocialStatusId, f.DeclaredHouseholdSize, f.Address, f.Notes, f.IsActive,
        f.RegisteredOn, f.CaseTypes, f.Priority,
        f.Head is null ? null : new LegacyHead(f.Head.BeneficiaryId, f.Head.BeneficiaryNumber, f.Head.FullNameAr, f.Head.NationalId),
        f.MembersCount, f.IncomeStatus, f.MonthlyIncome, f.IncomeSources, f.MergedInto, f.HasOrphans, f.HasDisabledMember,
        f.MatchedBeneficiary);
}

internal sealed record LegacyHead(Guid MemberId, string MemberNumber, string FullNameAr, string? NationalId);
