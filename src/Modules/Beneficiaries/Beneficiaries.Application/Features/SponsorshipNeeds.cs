using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Events;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using Finance.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SharedKernel;

namespace Beneficiaries.Application.Features;

/// <summary>
/// SPM (plan §4.4, UI spec §7): the household's «بنود كفالة» with what covers each one this month - read through Finance's
/// <see cref="IFamilySponsorshipReader.CoverageAsync"/> (counts and amounts only). Inventory.Beneficiaries.View; lines under
/// a sensitive root need Members.Health (M6); the money (covered, uncovered, linked amounts) is null without
/// Finance.Sponsorships.View.
/// </summary>
internal sealed class GetFamilySponsorshipNeedsHandler(
    BeneficiariesDbContext db, ISponsorshipNeedDirectory directory, IFamilySponsorshipReader sponsorships, ICurrentUser currentUser,
    TimeProvider timeProvider) : IQueryHandler<GetFamilySponsorshipNeedsQuery, IReadOnlyList<FamilySponsorshipNeed>>
{
    public async Task<Result<IReadOnlyList<FamilySponsorshipNeed>>> HandleAsync(GetFamilySponsorshipNeedsQuery query, CancellationToken ct = default)
    {
        if (!await db.Families.AsNoTracking().AnyAsync(f => f.Id == query.FamilyId, ct))
        {
            return Result.Failure<IReadOnlyList<FamilySponsorshipNeed>>(Domain.Errors.FamilyErrors.NotFound);
        }

        IReadOnlyList<SponsorshipNeedLine> lines = await directory.GetForFamilyAsync(query.FamilyId, currentUser.HasHealth(), ct);
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        DateOnly month = new(today.Year, today.Month, 1);
        IReadOnlyDictionary<Guid, IReadOnlyList<LinkedSponsorship>> coverage =
            await sponsorships.CoverageAsync([.. lines.Select(l => l.Id)], month, ct);
        bool money = currentUser.HasPermission(FinancePermissions.Sponsorships.View);
        return Result.Success<IReadOnlyList<FamilySponsorshipNeed>>([.. lines.Select(l =>
        {
            IReadOnlyList<LinkedSponsorship> linked = coverage.GetValueOrDefault(l.Id) ?? [];
            decimal covered = linked.Where(s => s.ActiveInMonth).Sum(s => s.MonthlyAmount);
            return new FamilySponsorshipNeed(
                l, money ? covered : null, money ? Math.Max(l.MonthlyAmount - covered, 0m) : null,
                money ? linked : [.. linked.Select(s => s with { MonthlyAmount = 0m })]);
        })]);
    }
}

/// <summary>
/// SPM (D-9b, owner S1, M1): Finance created a sponsorship for this line with «تعليم البند "مكفول"». Under the family key,
/// an Open or Waiting line moves to InProgress («مكفول») with the note «كُفل البند عبر SPN_…» (the line's status note plus
/// its audit row are the trail - DV-2); InProgress, Fulfilled, Cancelled and a missing line are left alone. Idempotent
/// (the inbox dedupes, and a replay finds the line already InProgress). Never throws for a business reason.
/// </summary>
internal sealed class SponsorshipNeedSponsoredHandler(
    BeneficiariesDbContext db, TimeProvider timeProvider, ILogger<SponsorshipNeedSponsoredHandler> logger)
    : IIntegrationEventHandler<SponsorshipNeedSponsored>
{
    public const string NotePrefix = "كُفل البند عبر ";

    /// <summary>RVF (gap): a Waiting line that becomes «مكفول» takes back the waiting mark IT put on its person / family - only
    /// when their waiting reason is this line's (its note, or the fixed medical reason) and no other line of theirs still waits.
    /// A mark set by hand for another reason is left alone.</summary>
    private async Task ClearWaitingSetByAsync(Need need, Guid lineId, string waitingNote, DateOnly today, CancellationToken ct)
    {
        bool Ours(string? reason) => reason == waitingNote || reason == NeedWaiting.SensitiveReason || reason == NeedWaiting.AddedWaitingReason;
        if (need.BeneficiaryId is Guid pid
            && await db.Beneficiaries.FirstOrDefaultAsync(b => b.Id == pid && b.IsWaiting, ct) is { } person
            && Ours(person.WaitingReason)
            && !await db.NeedLines.AnyAsync(l => l.Id != lineId && l.Status == NeedLineStatus.Waiting
                && db.Needs.Any(n => n.Id == l.NeedId && n.BeneficiaryId == pid), ct))
        {
            person.SetWaiting(false, today, null);
        }

        Domain.Family family = await db.Families.FirstAsync(f => f.Id == need.FamilyId, ct);
        if (family.Status == Domain.FamilyStatus.Waiting && Ours(family.StatusReason)
            && !await db.NeedLines.AnyAsync(l => l.Id != lineId && l.Status == NeedLineStatus.Waiting
                && db.Needs.Any(n => n.Id == l.NeedId && n.FamilyId == family.Id), ct))
        {
            family.ChangeStatus(Domain.FamilyStatus.Active, today, null);
        }
    }

    public async Task HandleAsync(SponsorshipNeedSponsored @event, CancellationToken ct)
    {
        Result<(NeedLine Line, Need Need)> loaded = await NeedWrites.LoadLineAsync(db, @event.NeedLineId, health: true, ct);
        if (loaded.IsFailure)
        {
            logger.LogWarning("SPM: need line {LineId} for sponsorship {Number} not found - nothing marked", @event.NeedLineId, @event.SponsorshipNumber);
            return;
        }

        (NeedLine line, Need need) = loaded.Value;
        if (line.Status is not (NeedLineStatus.Open or NeedLineStatus.Waiting))
        {
            return;
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        string? waitingNote = line.Status == NeedLineStatus.Waiting ? line.StatusNote : null;
        line.ChangeStatus(NeedLineStatus.InProgress, today, NotePrefix + @event.SponsorshipNumber);
        if (waitingNote is not null)
        {
            await ClearWaitingSetByAsync(need, line.Id, waitingNote, today, ct);
        }

        await NeedWrites.RecomputeAsync(db, need, ct);
    }
}
