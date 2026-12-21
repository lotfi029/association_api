using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using Beneficiaries.Infrastructure.Needs;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using SharedKernel;

namespace Beneficiaries.Application.Features.Needs;

/// <summary>Inventory.Beneficiaries.Update. <c>PUT /api/needs/{id}</c> (04, D15): a Draft need changes in every field
/// (D4: the method too - an «مخزني» need may become «مالي»); a final one only in its notes. D24: while a Draft document made
/// from it waits, the need is frozen (<c>Need.HasLiveDocument</c>).</summary>
internal sealed class UpdateNeedHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider, NeedSources sources, IEnumerable<INeedUsageProbe> probes)
    : ICommandHandler<UpdateNeedCommand>
{
    public async Task<Result> HandleAsync(UpdateNeedCommand command, CancellationToken ct = default)
    {
        Result<Need> loaded = await NeedLoad.ForWriteAsync(db, command.NeedId, currentUser.HasHealth(), ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        Need need = loaded.Value!;
        if (!need.IsDraft)
        {
            // D15: a final need keeps every field; the body is compared as sent, with no re-check of ids it already holds.
            Result notes = need.Edit(NeedRawFields.From(command.Need, need));
            return notes.IsFailure ? notes : await SaveAsync(need, ct);
        }

        (_, string drafts) = await NeedUsages.DescribeAsync(probes, [need.Id], ct);
        if (drafts.Length > 0)
        {
            return NeedErrors.HasLiveDocument(drafts);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Result<NeedFields> fields = await new NeedInputResolver(db, currentUser, sources).ResolveAsync(need.FamilyId, command.Need, need, today, ct);
        Result edited = fields.IsFailure ? fields.Error : need.Edit(fields.Value!);
        return edited.IsFailure ? edited : await SaveAsync(need, ct);
    }

    private async Task<Result> SaveAsync(Need need, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        await FamilyTotalsService.RecomputeAsync(db, need.FamilyId, ct);
        return Result.Success();
    }
}

/// <summary>D15: the body of an edit to a final need, read as fields without any lookup - only the notes may differ, so a
/// difference anywhere else is <c>Need.NotDraft</c>. An amount the caller can't see (null) counts as unchanged.</summary>
internal static class NeedRawFields
{
    public static NeedFields From(NeedInput input, Need need)
    {
        NeedInputNames.TryParse(input, out bool finance, out NeedPriority priority, out NeedLendingPeriod period);
        NeedKind kind = finance ? NeedKind.Finance : need.Kind == NeedKind.Finance ? NeedKind.Issue : need.Kind;
        NeedStockFields? stock = input.ItemId is Guid item
            ? new NeedStockFields(item, input.Quantity ?? 0, false, input.WarehouseId,
                new NeedReceiver(input.ReceiverName, input.ReceiverNationalId, input.ReceiverPhone), period)
            : null;
        NeedMoneyFields? money = finance
            ? new NeedMoneyFields(input.Amount ?? need.Amount ?? 0, input.AccountId, need.FundId, input.ExpenseCategoryId)
            : null;
        return new NeedFields(input.BeneficiaryId, input.CategoryId, kind, stock, money, input.Description, priority, input.NeededBy, input.Notes);
    }
}
