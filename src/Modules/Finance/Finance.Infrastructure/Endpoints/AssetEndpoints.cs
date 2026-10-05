using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Csv;
using BuildingBlocks.Web.Results;
using Finance.Contracts;
using Finance.Contracts.Assets;
using Finance.Domain.Enums;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Finance.Infrastructure.Endpoints;

/// <summary>Rev. 2 L6: fixed assets under <c>/api/finance/assets</c>. Reads need <c>Finance.Assets.View</c>; categories,
/// create, edit and remove <c>Assets.Manage</c>; dispose and restore <c>Assets.Dispose</c>; the depreciation run and its
/// undo <c>Assets.Depreciate</c>.</summary>
internal sealed class AssetEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/finance/assets").WithTags("Finance.Assets");

        g.MapGet("/purchase-candidates", async (IQueryHandler<GetAssetPurchaseCandidatesQuery, IReadOnlyList<AssetPurchaseCandidate>> handler, CancellationToken ct,
                Guid? fundId = null) =>
            (await handler.HandleAsync(new GetAssetPurchaseCandidatesQuery(fundId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Assets.Manage);

        g.MapGet("/categories", async (IQueryHandler<GetAssetCategoriesQuery, IReadOnlyList<AssetCategoryItem>> handler, CancellationToken ct, bool includeInactive = false) =>
            (await handler.HandleAsync(new GetAssetCategoriesQuery(includeInactive), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Assets.View);

        g.MapPost("/categories", async (CategoryRequest request, ICommandHandler<CreateAssetCategoryCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CreateAssetCategoryCommand(request.NameAr, request.DefaultLifeYears), ct))
                .Match(id => Results.Created($"/api/finance/assets/categories/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Assets.Manage);

        g.MapPut("/categories/{id:guid}", async (Guid id, CategoryRequest request, ICommandHandler<UpdateAssetCategoryCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateAssetCategoryCommand(id, request.NameAr, request.DefaultLifeYears), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Assets.Manage);

        g.MapPost("/categories/{id:guid}/status", async (Guid id, StatusRequest request, ICommandHandler<SetAssetCategoryActiveCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetAssetCategoryActiveCommand(id, request.IsActive), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Assets.Manage);

        g.MapGet("/", async (HttpContext http, ICurrentUser user, IQueryHandler<GetAssetsQuery, AssetRegister> handler, CancellationToken ct,
                Guid? categoryId = null, Guid? fundId = null, string? status = null, Guid? custodianId = null, string? search = null,
                int? page = null, int? pageSize = null, string? format = null) =>
            await FinanceReportEndpoints.Respond(user, format,
                export => handler.HandleAsync(new GetAssetsQuery(categoryId, fundId, status, custodianId, search, page, pageSize, export), ct),
                AssetCsv.Register, _ => "assets.csv", r => ListResults.WriteTotal(r.Items, http)))
            .RequirePermission(FinancePermissions.Assets.View);

        g.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetAssetQuery, AssetDetail> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetAssetQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Assets.View);

        g.MapGet("/{id:guid}/history", async (Guid id, IQueryHandler<GetAssetHistoryQuery, IReadOnlyList<AssetHistoryItem>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetAssetHistoryQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Assets.View);

        g.MapPost("/", async (CreateAssetCommand command, ICommandHandler<CreateAssetCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/finance/assets/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Assets.Manage);

        g.MapPut("/{id:guid}", async (Guid id, UpdateRequest r, ICommandHandler<UpdateAssetCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateAssetCommand(
                id, r.NameAr, r.CategoryId, r.FundId, r.AcquiredOn, r.Cost, r.OpeningDepreciation, r.LifeYears, r.Location, r.CustodianEmployeeId, r.Notes), ct))
                .Match(Results.NoContent, e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Assets.Manage);

        g.MapDelete("/{id:guid}", async (Guid id, ICommandHandler<RemoveAssetCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new RemoveAssetCommand(id), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Assets.Manage);

        g.MapPost("/{id:guid}/dispose", async (Guid id, DisposeRequest r, ICommandHandler<DisposeAssetCommand, AssetDisposalResult> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new DisposeAssetCommand(id, r.Date, r.Type, r.SaleTransactionId, r.Reason), ct)).Match(Results.Ok, e => e.ToProblem()))
            .RequirePermission(FinancePermissions.Assets.Dispose);

        g.MapPost("/{id:guid}/restore", async (Guid id, ICommandHandler<RestoreAssetCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new RestoreAssetCommand(id), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Assets.Dispose);

        g.MapPost("/depreciation", async (RunDepreciationCommand command, ICommandHandler<RunDepreciationCommand, DepreciationRunResult> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Assets.Depreciate);

        g.MapDelete("/depreciation/{year:int}/{month:int}", async (int year, int month, ICommandHandler<UndoDepreciationCommand, int> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UndoDepreciationCommand(year, month), ct)).Match(n => Results.Ok(new { deleted = n }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Assets.Depreciate);
    }

    private sealed record CategoryRequest(string NameAr, int DefaultLifeYears);

    private sealed record StatusRequest(bool IsActive);

    private sealed record UpdateRequest(
        string NameAr, Guid CategoryId, Guid FundId, DateOnly AcquiredOn, decimal Cost, decimal OpeningDepreciation, int LifeYears, string? Location,
        Guid? CustodianEmployeeId, string? Notes);

    private sealed record DisposeRequest(DateOnly Date, string Type, Guid? SaleTransactionId, string Reason);
}

/// <summary>The asset register as CSV: Arabic headers, enum values through <see cref="FinanceEnumLabels"/>, cells through
/// <see cref="CsvFormat"/>, then one totals line.</summary>
internal static class AssetCsv
{
    public static string Register(AssetRegister register)
    {
        var lines = new List<string>
        {
            CsvFormat.Row("الرقم", "الأصل", "الفئة", "الصندوق", "المصدر", "تاريخ الاقتناء", "التكلفة", "الإهلاك السابق", "العمر (سنوات)", "الإهلاك الشهري",
                "مجمع الإهلاك", "القيمة الدفترية", "مستند الشراء", "المتبرع", "الموقع", "العهدة", "الحالة", "تاريخ الاستبعاد", "نوع الاستبعاد"),
        };
        foreach (AssetItem a in register.Items)
        {
            lines.Add(CsvFormat.Row(
                a.Number, a.NameAr, a.CategoryNameAr, a.FundNameAr, FinanceEnumLabels.Ar<AssetSource>(a.Source), a.AcquiredOn, a.Cost, a.OpeningDepreciation,
                a.LifeYears, a.Monthly, a.Accumulated, a.BookValue, a.PurchaseNumber, a.DonorNameAr, a.Location, a.CustodianNameAr,
                FinanceEnumLabels.Ar<AssetStatus>(a.Status), a.DisposedOn, a.DisposalType is null ? null : FinanceEnumLabels.Ar<DisposalType>(a.DisposalType)));
        }

        lines.Add(CsvFormat.Row("الإجمالي", null, null, null, null, null, register.TotalCost, null, null, null, register.TotalAccumulated, register.TotalBookValue));
        return string.Join(Environment.NewLine, lines) + Environment.NewLine;
    }
}
