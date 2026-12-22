using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using Beneficiaries.Infrastructure.Needs;
using BuildingBlocks;
using Finance.Contracts;
using Finance.Contracts.Funds;
using Inventory.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features.Needs;

/// <summary>NWF (04 <c>NeedInput</c>): turns a create / Draft-edit body into <see cref="NeedFields"/>. Runs the root rules,
/// fixes the kind from the item (D2), and checks every id against its owner module. Empty document fields stay empty - the
/// need is saved «بيانات ناقصة» (D23/D24). On an edit (<paramref name="current"/> set) a value the need already holds is kept
/// without a new check, so a field the caller can't see (an amount without Finance.Transactions.View) is not lost.</summary>
internal sealed class NeedInputResolver(BeneficiariesDbContext db, ICurrentUser currentUser, NeedSources sources)
{
    public async Task<Result<NeedFields>> ResolveAsync(Guid familyId, NeedInput input, Need? current, DateOnly today, CancellationToken ct)
    {
        if (!NeedInputNames.TryParse(input, out bool finance, out NeedPriority priority, out NeedLendingPeriod period))
        {
            return CaseDataErrors.EnumInvalid;
        }

        Result<NeedCategory> root = await new NeedRootRules(db).CheckAsync(
            familyId, input.BeneficiaryId, input.CategoryId, current?.CategoryId, currentUser.HasHealth(), today, ct);
        if (root.IsFailure)
        {
            return root.Error;
        }

        Result<(NeedKind Kind, NeedStockFields? Stock, NeedMoneyFields? Money)> shape = finance
            ? await ResolveMoneyAsync(input, current, ct)
            : await ResolveStockAsync(familyId, input, period, current, ct);
        if (shape.IsFailure)
        {
            return shape.Error;
        }

        (NeedKind kind, NeedStockFields? stock, NeedMoneyFields? money) = shape.Value;
        return new NeedFields(
            input.BeneficiaryId, input.CategoryId, kind, stock, money, input.Description, priority, input.NeededBy, input.Notes);
    }

    private async Task<Result<(NeedKind, NeedStockFields?, NeedMoneyFields?)>> ResolveStockAsync(
        Guid familyId, NeedInput input, NeedLendingPeriod period, Need? current, CancellationToken ct)
    {
        if (input.ItemId is not Guid itemId || input.Quantity is not decimal quantity)
        {
            return NeedErrors.ItemRequired;
        }

        ProductRef? item = (await sources.Products.GetAsync([itemId], ct)).FirstOrDefault();
        bool kept = itemId == current?.ItemId;
        if (item is null || item.IsTemplate || !item.HasUnit || !item.IsActive && !kept)
        {
            return NeedErrors.ItemNotFound;
        }

        Result<Guid?> warehouse = await WarehouseAsync(itemId, input.WarehouseId, current, ct);
        if (warehouse.IsFailure)
        {
            return warehouse.Error;
        }

        // D2: «مخزني» + a lendable item = a lending need (devices, whole units), any other item = a stock issue.
        NeedKind kind = item.IsLendable ? NeedKind.Lending : NeedKind.Issue;
        NeedReceiver? receiver = kind == NeedKind.Lending ? await ReceiverAsync(familyId, input, current, ct) : null;
        return (kind, new NeedStockFields(itemId, quantity, !item.AllowsFractions, warehouse.Value, receiver, period), null);
    }

    /// <summary>The warehouse must be an active main warehouse (Inventory's, not the kitchen store). None given: the default
    /// warehouse for needs, with stock or not (owner, 2026-12-22); with no default set, the one with the most free stock of the
    /// item (03), or empty - «بيانات ناقصة» - when no warehouse holds any.</summary>
    private async Task<Result<Guid?>> WarehouseAsync(Guid itemId, Guid? requested, Need? current, CancellationToken ct)
    {
        if (requested is Guid kept && kept == current?.WarehouseId)
        {
            return requested;
        }

        List<WarehouseRef> main = [.. (await sources.Warehouses.GetAllAsync("Main", ct)).Where(w => w.IsActive && !w.IsKitchenStore)];
        if (requested is Guid id)
        {
            return main.Any(w => w.Id == id) ? requested : NeedErrors.WarehouseNotFound;
        }

        if (await sources.Warehouses.GetNeedsDefaultAsync(ct) is { } standard)
        {
            return standard.Id;
        }

        if (main.Count == 0)
        {
            return (Guid?)null;
        }

        IReadOnlyList<StockAvailability> free = await sources.Stock.GetAsync([.. main.Select(w => new StockKey(itemId, w.Id))], ct);
        var codes = main.ToDictionary(w => w.Id, w => w.Code);
        StockAvailability? best = free.Where(a => a.ActualQty - a.DraftIssueQty > 0)
            .OrderByDescending(a => a.ActualQty - a.DraftIssueQty).ThenBy(a => codes[a.WarehouseId], StringComparer.Ordinal).FirstOrDefault();
        return best?.WarehouseId;
    }

    /// <summary>01: a lending's receiver defaults to the family head (on create only - an edit keeps what the user left).</summary>
    private async Task<NeedReceiver> ReceiverAsync(Guid familyId, NeedInput input, Need? current, CancellationToken ct)
    {
        if (current is not null || !string.IsNullOrWhiteSpace(input.ReceiverName))
        {
            return new NeedReceiver(input.ReceiverName, input.ReceiverNationalId, input.ReceiverPhone);
        }

        var head = await db.Beneficiaries.AsNoTracking()
            .Where(b => b.FamilyId == familyId && b.IsHead && b.Status == BeneficiaryStatus.Active)
            .Select(b => new { b.FullNameAr, b.NationalId, b.Phone }).FirstOrDefaultAsync(ct);
        return head is null
            ? new NeedReceiver(null, input.ReceiverNationalId, input.ReceiverPhone)
            : new NeedReceiver(head.FullNameAr, input.ReceiverNationalId ?? head.NationalId, input.ReceiverPhone ?? head.Phone);
    }

    private async Task<Result<(NeedKind, NeedStockFields?, NeedMoneyFields?)>> ResolveMoneyAsync(NeedInput input, Need? current, CancellationToken ct)
    {
        // A caller without Finance.Transactions.View reads the amount as null; sending it back null keeps the stored one.
        decimal? amount = input.Amount ?? (current?.Kind == NeedKind.Finance && !currentUser.HasPermission(FinancePermissions.Transactions.View)
            ? current.Amount
            : null);
        if (amount is not decimal value)
        {
            return NeedErrors.AmountRequired;
        }

        Result<AccountRef?> account = await AccountAsync(input.AccountId, current, ct);
        if (account.IsFailure)
        {
            return account.Error;
        }

        bool mayChoose = currentUser.HasPermission(FinancePermissions.Transactions.View);
        Guid? category = input.ExpenseCategoryId ?? (mayChoose ? null : current?.ExpenseCategoryId);
        if (category is Guid c && c != current?.ExpenseCategoryId && await sources.ExpenseCategories.GetAsync(c, ct) is not { IsActive: true })
        {
            return NeedErrors.ExpenseCategoryNotFound;
        }

        category ??= (await sources.ExpenseCategories.GetNeedsDefaultAsync(ct))?.Id;

        // Only a caller who may choose accounts can empty the account (and only when no default is set).
        bool keep = input.AccountId is not null || !mayChoose;
        Guid? accountId = account.Value?.Id ?? (keep ? current?.AccountId : null);
        Guid? fundId = account.Value?.FundId ?? (accountId is not null ? current?.FundId : null);
        return (NeedKind.Finance, null, new NeedMoneyFields(value, accountId, fundId, category));
    }

    /// <summary>Owner correction (N1 step 4): an account is accepted only from a caller with Finance.Transactions.View and
    /// only inside their funds; anything else is 404, as if the account didn't exist. The account the need already holds is
    /// kept as is (null result = keep).
    /// None given: the default account for needs (owner, 2026-12-22), whoever the caller is. A caller without that permission
    /// can send the default back on a need with no account yet, but never changes the account a need holds.</summary>
    private async Task<Result<AccountRef?>> AccountAsync(Guid? requested, Need? current, CancellationToken ct)
    {
        bool mayChoose = currentUser.HasPermission(FinancePermissions.Transactions.View);
        if (requested is Guid same && same == current?.AccountId || requested is null && current?.AccountId is not null && !mayChoose)
        {
            return (AccountRef?)null;
        }

        if (requested is not Guid id)
        {
            return await sources.Accounts.GetNeedsDefaultAsync(ct);
        }

        if (!mayChoose)
        {
            return current?.AccountId is null && await sources.Accounts.GetNeedsDefaultAsync(ct) is { } standard && standard.Id == id
                ? standard
                : NeedErrors.AccountNotFound;
        }

        AccountRef? account = await sources.Accounts.GetInScopeAsync(id, ct);
        return account is { IsActive: true } ? account : NeedErrors.AccountNotFound;
    }
}

/// <summary>The input's string enums (04): <c>kind</c> Inventory | Finance, <c>priority</c> Urgent | Normal (default
/// Normal), <c>periodType</c> Open | Fixed (default Open).</summary>
internal static class NeedInputNames
{
    public static bool TryParse(NeedInput input, out bool finance, out NeedPriority priority, out NeedLendingPeriod period)
    {
        finance = input.Kind == NeedInputKinds.Finance;
        bool kind = finance || input.Kind == NeedInputKinds.Inventory;
        bool p = NeedEnums.TryParse(input.Priority, NeedPriority.Normal, out priority);
        bool l = NeedEnums.TryParse(input.PeriodType, NeedLendingPeriod.Open, out period);
        return kind && p && l;
    }
}
