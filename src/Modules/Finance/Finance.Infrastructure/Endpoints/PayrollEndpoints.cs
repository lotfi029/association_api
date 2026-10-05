using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Finance.Contracts;
using Finance.Contracts.Payroll;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Finance.Infrastructure.Endpoints;

/// <summary>Rev. 2 L7: payroll posting under <c>/api/finance/payroll</c>. Reads need <c>Finance.Payroll.View</c>; every
/// write (the sheet, its lines, no-payroll, post, reverse) <c>Finance.Payroll.Post</c>.</summary>
internal sealed class PayrollEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder g = app.MapGroup("/api/finance/payroll").WithTags("Finance.Payroll");

        g.MapGet("/", async (IQueryHandler<GetPayrollsQuery, IReadOnlyList<PayrollItem>> handler, CancellationToken ct, int? year = null) =>
            (await handler.HandleAsync(new GetPayrollsQuery(year), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Payroll.View);

        g.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetPayrollQuery, PayrollItem> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetPayrollQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Payroll.View);

        g.MapGet("/{id:guid}/accounts", async (Guid id, IQueryHandler<GetPayrollAccountsQuery, IReadOnlyList<PayrollFundAccounts>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetPayrollAccountsQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Payroll.Post);

        g.MapPost("/", async (CreatePayrollCommand command, ICommandHandler<CreatePayrollCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/finance/payroll/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Payroll.Post);

        g.MapPut("/{id:guid}/lines", async (Guid id, LinesRequest request, ICommandHandler<UpdatePayrollLinesCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdatePayrollLinesCommand(id, request.Lines), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Payroll.Post);

        g.MapPost("/{id:guid}/no-payroll", async (Guid id, ICommandHandler<MarkNoPayrollCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new MarkNoPayrollCommand(id), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Payroll.Post);

        g.MapPost("/{id:guid}/post", async (Guid id, PostRequest request, ICommandHandler<PostPayrollCommand, PayrollPostResult> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new PostPayrollCommand(id, request.Accounts), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Payroll.Post);

        g.MapPost("/{id:guid}/reverse", async (Guid id, ReasonRequest request, ICommandHandler<ReversePayrollCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ReversePayrollCommand(id, request.Reason), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(FinancePermissions.Payroll.Post);
    }

    private sealed record LinesRequest(IReadOnlyList<PayrollLineInput> Lines);

    private sealed record PostRequest(IReadOnlyList<PayrollAccountInput> Accounts);

    private sealed record ReasonRequest(string Reason);
}
