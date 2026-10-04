using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Finance.Contracts;
using Finance.Contracts.Loans;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Finance.Infrastructure.Endpoints;

/// <summary>Rev. 2 L2: the loan sheet's settings (centers, villages, projects, funding types, the two loan settings), the
/// borrowers, and the loans officer's lookups. Reads need <c>Finance.Loans.View</c>; setup changes
/// <c>Finance.Loans.Setup</c>; borrower changes <c>Finance.Loans.Manage</c>.</summary>
internal sealed class LoanSetupEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder loans = app.MapGroup("/api/finance/loans").WithTags("Finance.Loans");
        MapCenters(loans);
        MapVillages(loans);
        MapProjects(loans);
        MapProducts(loans);
        MapSettings(loans);
        MapLookups(loans.MapGroup("/lookups"));
        MapBorrowers(app.MapGroup("/api/finance/borrowers").WithTags("Finance.Loans"));
    }

    private static void MapCenters(RouteGroupBuilder g)
    {
        g.MapGet("/centers", async (IQueryHandler<GetLoanCentersQuery, IReadOnlyList<LoanCenterItem>> handler, CancellationToken ct, bool includeInactive = false) =>
            (await handler.HandleAsync(new GetLoanCentersQuery(includeInactive), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.View);

        g.MapPost("/centers", async (NameRequest request, ICommandHandler<CreateLoanCenterCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CreateLoanCenterCommand(request.NameAr), ct)).Match(id => Results.Created($"/api/finance/loans/centers/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Setup);

        g.MapPut("/centers/{id:guid}", async (Guid id, NameRequest request, ICommandHandler<UpdateLoanCenterCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateLoanCenterCommand(id, request.NameAr), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Setup);

        g.MapPost("/centers/{id:guid}/status", async (Guid id, StatusRequest request, ICommandHandler<SetLoanCenterActiveCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetLoanCenterActiveCommand(id, request.IsActive), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Setup);
    }

    private static void MapVillages(RouteGroupBuilder g)
    {
        g.MapGet("/villages", async (IQueryHandler<GetLoanVillagesQuery, IReadOnlyList<LoanVillageItem>> handler, CancellationToken ct, Guid? centerId = null, bool includeInactive = false) =>
            (await handler.HandleAsync(new GetLoanVillagesQuery(centerId, includeInactive), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.View);

        g.MapPost("/villages", async (VillageRequest request, ICommandHandler<CreateLoanVillageCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CreateLoanVillageCommand(request.CenterId, request.NameAr), ct)).Match(id => Results.Created($"/api/finance/loans/villages/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Setup);

        g.MapPut("/villages/{id:guid}", async (Guid id, VillageRequest request, ICommandHandler<UpdateLoanVillageCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateLoanVillageCommand(id, request.CenterId, request.NameAr), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Setup);

        g.MapPost("/villages/{id:guid}/status", async (Guid id, StatusRequest request, ICommandHandler<SetLoanVillageActiveCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetLoanVillageActiveCommand(id, request.IsActive), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Setup);
    }

    private static void MapProjects(RouteGroupBuilder g)
    {
        g.MapGet("/projects", async (IQueryHandler<GetLoanProjectsQuery, IReadOnlyList<LoanProjectItem>> handler, CancellationToken ct, bool includeInactive = false) =>
            (await handler.HandleAsync(new GetLoanProjectsQuery(includeInactive), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.View);

        g.MapPost("/projects", async (NameRequest request, ICommandHandler<CreateLoanProjectCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CreateLoanProjectCommand(request.NameAr), ct)).Match(id => Results.Created($"/api/finance/loans/projects/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Setup);

        g.MapPut("/projects/{id:guid}", async (Guid id, NameRequest request, ICommandHandler<UpdateLoanProjectCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateLoanProjectCommand(id, request.NameAr), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Setup);

        g.MapPost("/projects/{id:guid}/status", async (Guid id, StatusRequest request, ICommandHandler<SetLoanProjectActiveCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetLoanProjectActiveCommand(id, request.IsActive), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Setup);
    }

    private static void MapProducts(RouteGroupBuilder g)
    {
        g.MapGet("/products", async (IQueryHandler<GetLoanProductsQuery, IReadOnlyList<LoanProductItem>> handler, CancellationToken ct, bool includeInactive = false) =>
            (await handler.HandleAsync(new GetLoanProductsQuery(includeInactive), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.View);

        g.MapGet("/products/{id:guid}", async (Guid id, IQueryHandler<GetLoanProductQuery, LoanProductItem> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetLoanProductQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.View);

        g.MapPost("/products", async (ProductRequest request, ICommandHandler<CreateLoanProductCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CreateLoanProductCommand(request.NameAr, request.Amount, request.DiscountRate, request.Months, request.Notes), ct))
                .Match(id => Results.Created($"/api/finance/loans/products/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Setup);

        g.MapPut("/products/{id:guid}", async (Guid id, ProductRequest request, ICommandHandler<UpdateLoanProductCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateLoanProductCommand(id, request.NameAr, request.Amount, request.DiscountRate, request.Months, request.Notes), ct))
                .Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Setup);

        g.MapPost("/products/{id:guid}/status", async (Guid id, StatusRequest request, ICommandHandler<SetLoanProductActiveCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetLoanProductActiveCommand(id, request.IsActive), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Setup);
    }

    private static void MapSettings(RouteGroupBuilder g)
    {
        g.MapGet("/settings", async (IQueryHandler<GetLoanSettingsQuery, LoanSettings> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetLoanSettingsQuery(), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.View);

        g.MapPut("/settings", async (UpdateLoanSettingsCommand command, ICommandHandler<UpdateLoanSettingsCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Setup);
    }

    private static void MapLookups(RouteGroupBuilder g)
    {
        g.MapGet("/accounts", async (IQueryHandler<GetLoanAccountLookupQuery, IReadOnlyList<LoanAccountLookupItem>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetLoanAccountLookupQuery(), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.View);

        g.MapGet("/centers", async (IQueryHandler<GetLoanCentersQuery, IReadOnlyList<LoanCenterItem>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetLoanCentersQuery(false), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.View);

        g.MapGet("/villages", async (IQueryHandler<GetLoanVillagesQuery, IReadOnlyList<LoanVillageItem>> handler, CancellationToken ct, Guid? centerId = null) =>
            (await handler.HandleAsync(new GetLoanVillagesQuery(centerId, false), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.View);

        g.MapGet("/projects", async (IQueryHandler<GetLoanProjectsQuery, IReadOnlyList<LoanProjectItem>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetLoanProjectsQuery(false), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.View);

        g.MapGet("/products", async (IQueryHandler<GetLoanProductLookupQuery, IReadOnlyList<LoanProductLookupItem>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetLoanProductLookupQuery(), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.View);
    }

    private static void MapBorrowers(RouteGroupBuilder g)
    {
        g.MapGet("/", async (HttpContext http, IQueryHandler<GetBorrowersQuery, IReadOnlyList<BorrowerItem>> handler, CancellationToken ct,
                string? search = null, Guid? centerId = null, Guid? villageId = null, bool includeInactive = false, int? page = null, int? pageSize = null) =>
            (await handler.HandleAsync(new GetBorrowersQuery(search, centerId, villageId, includeInactive, page, pageSize), ct))
                .Match(list => ListResults.Ok(list, http), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.View);

        g.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetBorrowerQuery, BorrowerDetail> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetBorrowerQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.View);

        g.MapPost("/", async (BorrowerRequest request, ICommandHandler<CreateBorrowerCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CreateBorrowerCommand(
                request.FullName, request.NationalId, request.Phone, request.CenterId, request.VillageId, request.BeneficiaryId, request.Notes), ct))
                .Match(id => Results.Created($"/api/finance/borrowers/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Manage);

        g.MapPut("/{id:guid}", async (Guid id, BorrowerRequest request, ICommandHandler<UpdateBorrowerCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateBorrowerCommand(
                id, request.FullName, request.NationalId, request.Phone, request.CenterId, request.VillageId, request.BeneficiaryId, request.Notes), ct))
                .Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Manage);

        g.MapPost("/{id:guid}/status", async (Guid id, StatusRequest request, ICommandHandler<SetBorrowerActiveCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetBorrowerActiveCommand(id, request.IsActive), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Loans.Manage);
    }

    private sealed record NameRequest(string NameAr);

    private sealed record VillageRequest(Guid CenterId, string NameAr);

    private sealed record StatusRequest(bool IsActive);

    private sealed record ProductRequest(string NameAr, decimal Amount, decimal DiscountRate, int Months, string? Notes);

    private sealed record BorrowerRequest(
        string FullName, string NationalId, string? Phone, Guid CenterId, Guid VillageId, Guid? BeneficiaryId, string? Notes);
}
