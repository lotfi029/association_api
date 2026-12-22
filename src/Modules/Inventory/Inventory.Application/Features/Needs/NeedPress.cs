using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web.Results;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Needs;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Needs;
using Microsoft.Extensions.DependencyInjection;
using SharedKernel;

namespace Inventory.Application.Features.Needs;

/// <summary>NWF N2: the bulk cap (bar: at most 200 needs per call, 400 above it) and distinct ids.</summary>
internal static class NeedPressInput
{
    public const int MaxNeeds = 200;

    public static void Rules<T>(AbstractValidator<T> v, Func<T, IReadOnlyList<Guid>?> ids)
    {
        v.RuleFor(c => ids(c)).NotEmpty().WithMessage("اختر احتياجًا واحدًا على الأقل.");
        v.RuleFor(c => ids(c)).Must(l => l is null || l.Count <= MaxNeeds).WithMessage($"مئتا احتياج على الأكثر في الطلب الواحد.");
        v.RuleFor(c => ids(c)).Must(l => l is null || l.Distinct().Count() == l.Count).WithMessage("الاحتياجات مكررة في الطلب.");
        v.RuleFor(c => ids(c)).Must(l => l is null || l.All(id => id != Guid.Empty)).WithMessage("معرّف احتياج غير صالح.");
    }
}

internal sealed class IssueFromNeedsValidator : AbstractValidator<IssueFromNeedsCommand>
{
    public IssueFromNeedsValidator() => NeedPressInput.Rules(this, c => c.NeedIds);
}

internal sealed class LendFromNeedsValidator : AbstractValidator<LendFromNeedsCommand>
{
    public LendFromNeedsValidator() => NeedPressInput.Rules(this, c => c.NeedIds);
}

internal sealed class BuyFromNeedsValidator : AbstractValidator<BuyFromNeedsCommand>
{
    public BuyFromNeedsValidator() => NeedPressInput.Rules(this, c => c.NeedIds);
}

/// <summary>
/// NWF N2 (04, D23/D24): the orchestration every press shares. The route permission is checked by the endpoint; the caller
/// must also be able to read needs (Inventory.Beneficiaries.View, 403) - a press never acts on a need its caller can't read.
/// The needs are read through <see cref="INeedDirectory"/> (health-sensitive ones only with Members.Health); one the caller
/// can't see is refused as Need.NotFound with no number. The rest are split into units (<see cref="NeedPressUnitCommand"/>),
/// each run in its own DI scope - its own DbContext and transaction - so a refused or failed unit leaves the others made.
/// </summary>
internal static class NeedPress
{
    public static bool CanSeeHealth(ICurrentUser user) => user.HasPermission(BeneficiariesPermissions.Members.Health);

    public static async Task<Result<NeedPressResult>> RunAsync(
        IServiceScopeFactory scopes, INeedDirectory directory, ICurrentUser user, IReadOnlyList<Guid> needIds,
        IReadOnlyDictionary<Guid, Guid>? chosen, bool preview, Func<IReadOnlyList<NeedRef>, Task<IReadOnlyList<NeedPressUnitCommand>>> plan, CancellationToken ct)
    {
        if (!user.HasPermission(BeneficiariesPermissions.Beneficiaries.View))
        {
            return Result.Failure<NeedPressResult>(NeedPressErrors.BeneficiariesViewRequired);
        }

        IReadOnlyList<NeedRef> visible = await directory.GetAsync(needIds, CanSeeHealth(user), ct);
        NeedPressPreview? state = preview ? new() : null;
        List<NeedPressPlan> planned = [];
        IReadOnlyList<NeedPressWarehouse>? choices = null;
        List<NeedPressDocument> made = [];
        List<NeedPressRefusal> refused = [.. needIds.Where(id => visible.All(n => n.Id != id)).Select(id => Refuse(id, null, NeedPressErrors.NotFound))];
        foreach (NeedPressUnitCommand unit in await plan(visible))
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            ICommandHandler<NeedPressUnitCommand, NeedPressResult> handler =
                scope.ServiceProvider.GetRequiredService<ICommandHandler<NeedPressUnitCommand, NeedPressResult>>();
            Result<NeedPressResult> done = await handler.HandleAsync(unit with { Warehouses = chosen, Preview = state }, ct);
            if (done.IsSuccess)
            {
                made.AddRange(done.Value!.Made);
                refused.AddRange(done.Value.Refused);
                planned.AddRange(done.Value.Planned ?? []);
                choices ??= done.Value.Warehouses;
                continue;
            }

            // The unit rolled back whole (e.g. Stock.Insufficient at the post): nothing was made, its needs stay Draft.
            refused.AddRange(unit.NeedIds.Select(id => Refuse(id, visible.FirstOrDefault(n => n.Id == id)?.Number, done.Error)));
        }

        List<Guid> order = [.. needIds];
        return new NeedPressResult(
            [.. made.OrderBy(d => d.Number, StringComparer.Ordinal)],
            [.. refused.OrderBy(r => order.IndexOf(r.NeedId))])
        {
            Planned = preview ? planned : null,
            Warehouses = preview ? choices ?? [] : null,
        };
    }

    public static NeedPressRefusal Refuse(Guid needId, string? number, Error error) =>
        new(needId, number, error.Code, error.LocalizedMessage(), error.Extensions);
}

/// <summary>POST /api/inventory/stock-issues/from-needs: one unit per family (its issues per warehouse share a transaction,
/// so a need split across warehouses is all-or-nothing).</summary>
internal sealed class IssueFromNeedsHandler(IServiceScopeFactory scopes, INeedDirectory directory, ICurrentUser user)
    : ICommandHandler<IssueFromNeedsCommand, NeedPressResult>
{
    public Task<Result<NeedPressResult>> HandleAsync(IssueFromNeedsCommand command, CancellationToken ct = default) =>
        NeedPress.RunAsync(scopes, directory, user, command.NeedIds, command.Warehouses, command.Preview, visible => Task.FromResult<IReadOnlyList<NeedPressUnitCommand>>(
            [.. visible.GroupBy(n => n.FamilyId).OrderBy(g => g.Key)
                .Select(g => new NeedPressUnitCommand(NeedPressKinds.Issue, [.. g.Select(n => n.Id)], null))]), ct);
}

/// <summary>POST /api/inventory/lendings/from-needs: one unit (one lending) per need.</summary>
internal sealed class LendFromNeedsHandler(IServiceScopeFactory scopes, INeedDirectory directory, ICurrentUser user)
    : ICommandHandler<LendFromNeedsCommand, NeedPressResult>
{
    public Task<Result<NeedPressResult>> HandleAsync(LendFromNeedsCommand command, CancellationToken ct = default) =>
        NeedPress.RunAsync(scopes, directory, user, command.NeedIds, command.Warehouses, command.Preview, visible => Task.FromResult<IReadOnlyList<NeedPressUnitCommand>>(
            [.. visible.OrderBy(n => n.Number, StringComparer.Ordinal).Select(n => new NeedPressUnitCommand(NeedPressKinds.Lending, [n.Id], null))]), ct);
}

/// <summary>POST /api/inventory/purchase-orders/from-needs: one unit (one Draft PO) per warehouse - the need's own, or the O1
/// default for a need with none.</summary>
internal sealed class BuyFromNeedsHandler(
    IServiceScopeFactory scopes, INeedDirectory directory, ICurrentUser user, InventoryDbContext db, IWarehouseContext warehouses)
    : ICommandHandler<BuyFromNeedsCommand, NeedPressResult>
{
    public Task<Result<NeedPressResult>> HandleAsync(BuyFromNeedsCommand command, CancellationToken ct = default) =>
        NeedPress.RunAsync(scopes, directory, user, command.NeedIds, command.Warehouses, command.Preview, async visible =>
        {
            Guid? fallback = await NeedPressWarehouses.DefaultPurchaseWarehouseAsync(db, warehouses, ct);
            return [.. visible.GroupBy(n => command.Warehouses?.GetValueOrDefault(n.Id) is Guid w && w != Guid.Empty ? w : n.WarehouseId ?? fallback ?? Guid.Empty).OrderBy(g => g.Key)
                .Select(g => new NeedPressUnitCommand(NeedPressKinds.Purchase, [.. g.Select(n => n.Id)], g.Key))];
        }, ct);
}

internal static class NeedPressKinds
{
    public const string Issue = "Issue";
    public const string Lending = "Lending";
    public const string Purchase = "Purchase";
}

/// <summary>NWF N2 (O1/O3): the warehouses a press may use.</summary>
internal static class NeedPressWarehouses
{
    /// <summary>O3: the family-issuable warehouses (active, not a kitchen store) the caller can write, by code.</summary>
    public static async Task<List<NeedWarehouse>> WritableAsync(InventoryDbContext db, IWarehouseContext context, CancellationToken ct) =>
        [.. (await NeedStock.FamilyWarehousesAsync(db, ct))
            .Where(w => context.CanOperateAllWarehouses || context.KeptWarehouseIds.Contains(w.Id))];

    /// <summary>O1: «شراء» for a need with no warehouse - the first active main warehouse by code that the caller can write
    /// (never a kitchen store). Null when there is none (the needs are then refused as Warehouse.NotFound).</summary>
    public static async Task<Guid?> DefaultPurchaseWarehouseAsync(InventoryDbContext db, IWarehouseContext context, CancellationToken ct) =>
        (await WritableAsync(db, context, ct)).FirstOrDefault(w => w.IsMain)?.Id;
}
