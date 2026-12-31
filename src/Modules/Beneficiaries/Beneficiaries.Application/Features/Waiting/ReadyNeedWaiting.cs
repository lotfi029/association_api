using Beneficiaries.Application.Features.Needs;
using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using Finance.Contracts;
using Finance.Contracts.Funds;
using Finance.Contracts.Needs;
using Inventory.Contracts;
using Inventory.Contracts.Needs;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Beneficiaries.Application.Features.Waiting;

/// <summary>Kinds 7 and 8: every need of «جاهزة للتنفيذ» on the needs page, by the page's own read of whose turn a need is
/// (<see cref="NeedBoardQuery.TagSetsAsync"/>), for whoever may finish it: stock, a loan, or money from the fund
/// that pays the needs.</summary>
internal sealed class ReadyNeedWaiting(BeneficiariesDbContext db, INeedSupplyReader supply, INeedExpenseReader expenses, IAccountDirectory accounts) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [FamilyKinds.NeedReadyToDeliver, FamilyKinds.MoneyNeedReadyToPay];

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        NeedTagSets sets = await NeedBoardQuery.TagSetsAsync(db.Needs.Where(n => n.Status == NeedStatus.Draft), supply, expenses, NeedCaller.Everyone, ct);
        Guid[] ready = [.. sets.Turns[NeedTurnNames.Now]];
        List<WaitingNeed> needs = ready.Length == 0 ? [] : await WaitingNeeds.ReadAsync(db, db.Needs.Where(n => ready.Contains(n.Id)), ct);
        Guid? paidFrom = needs.Exists(n => n.Kind == NeedKind.Finance) ? await accounts.GetNeedsFundIdAsync(ct) : null;
        return [.. needs.Select(n => Record(n, paidFrom))];
    }

    private static WaitingRecord Record(WaitingNeed need, Guid? paidFrom) => need.Kind switch
    {
        NeedKind.Finance => new WaitingRecord(FamilyKinds.MoneyNeedReadyToPay, need.Id, need.FamilyNameAr, [FinancePermissions.Transactions.Submit])
        {
            AllOf = need.AlsoNeeds(BeneficiariesPermissions.Needs.ViewMoney),
            FundId = paidFrom,
        },
        NeedKind.Lending => new WaitingRecord(FamilyKinds.NeedReadyToDeliver, need.Id, need.FamilyNameAr, [InventoryPermissions.Lending.Manage]) { AllOf = need.AlsoNeeds() },
        _ => new WaitingRecord(FamilyKinds.NeedReadyToDeliver, need.Id, need.FamilyNameAr, [InventoryPermissions.StockEntries.Submit]) { AllOf = need.AlsoNeeds() },
    };
}
