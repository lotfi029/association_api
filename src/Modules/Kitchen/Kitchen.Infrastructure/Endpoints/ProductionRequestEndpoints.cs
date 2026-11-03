using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Meals;
using Kitchen.Contracts.Production;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>KS-A2: the meal availability check (P6), the quick production request (P12) and the
/// meals-by-sponsor report (P3), under <c>/api/kitchen</c> as the plan names them.</summary>
internal sealed class ProductionRequestEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder kitchen = app.MapGroup("/api/kitchen").WithTags("Kitchen.ProductionRequests");

        kitchen.MapGet("/meals/{id:guid}/availability", async (
            Guid id, Guid kitchenId, int servings, DateOnly date, IQueryHandler<GetMealAvailabilityQuery, MealAvailability> handler, CancellationToken ct) =>
        {
            Result<MealAvailability> result = await handler.HandleAsync(new GetMealAvailabilityQuery(id, kitchenId, servings, date), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Meals.View);

        kitchen.MapPost("/production-requests", async (
            CreateProductionRequestCommand command, ICommandHandler<CreateProductionRequestCommand, ProductionRequestResult> handler, CancellationToken ct) =>
        {
            Result<ProductionRequestResult> result = await handler.HandleAsync(command, ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Production.Create);

        kitchen.MapGet("/reports/meals-by-sponsor", async (
            IQueryHandler<GetMealsBySponsorReportQuery, MealsBySponsorReportPage> handler, ICurrentUser currentUser, CancellationToken ct,
            Guid? kitchenId = null, DateOnly? from = null, DateOnly? to = null, int page = 0, int pageSize = 20, bool export = false) =>
        {
            if (export && !currentUser.HasPermission(KitchenPermissions.Reports.Export))
            {
                return Result.Failure<MealsBySponsorReportPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<MealsBySponsorReportPage> result = await handler.HandleAsync(new GetMealsBySponsorReportQuery(kitchenId, from, to, page, pageSize, export), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Reports.View);
    }
}
