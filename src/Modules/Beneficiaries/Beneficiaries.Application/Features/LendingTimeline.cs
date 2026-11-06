using System.Globalization;
using System.Text.Json;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Inventory.Contracts.Events;
using Microsoft.Extensions.Logging;
using SharedKernel;

namespace Beneficiaries.Application.Features;

/// <summary>
/// LR (plan §7.1, §7.3 «سجل المستفيد»): the Beneficiaries side of the lending events - ONE <see cref="FamilyEvent"/> per event
/// (category «الإعارة», <see cref="FamilyEventKind.LendingHandedOver"/> … ), the sentence as the ReasonText. Idempotent on the
/// event id through the inbox (<c>InboxDedupeDecorator</c>). The texts carry unit and document numbers and product names only -
/// never the purpose text or a need category (D15). A handler never throws for a business reason.
/// </summary>
internal static class LendingTimelineText
{
    public static string Date(DateOnly? d) => d?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";

    public static string Units(IEnumerable<LentUnitRef> units) => string.Join("، ", units.Select(u => $"{u.ProductNameAr} {u.UnitNumber}"));

    public static string Clip(string text) => text.Length <= FamilyEvent.ReasonTextMax ? text : text[..(FamilyEvent.ReasonTextMax - 1)] + "…";

    public static void Write(BeneficiariesDbContext db, Guid familyId, FamilyEventKind kind, string text, object payload, Guid? actor, DateTimeOffset at) =>
        FamilyEvent.Record(familyId, kind, FamilyReasonKind.Other, Clip(text), JsonSerializer.Serialize(payload), actor, at.UtcDateTime)
            .AddTo(db.FamilyEvents).ThrowIfFailed();
}

/// <summary>«استلم كرسي متحرك AST_000004 (LND_000012) — مفتوحة حتى الإرجاع». Plus D-L3 (the <c>BenefitRecorded</c> fallback):
/// the need line it fulfils moves Open / Waiting → Fulfilled «تم» (a one-time line) or InProgress «قيد التنفيذ».</summary>
internal sealed class LendingHandedOverHandler(BeneficiariesDbContext db, TimeProvider timeProvider, ILogger<LendingHandedOverHandler> logger)
    : IIntegrationEventHandler<LendingHandedOver>
{
    public async Task HandleAsync(LendingHandedOver e, CancellationToken ct)
    {
        string period = e.PeriodType == "Open" ? "مفتوحة حتى الإرجاع" : $"حتى {LendingTimelineText.Date(e.ExpectedReturnDate)}";
        LendingTimelineText.Write(
            db, e.FamilyId, FamilyEventKind.LendingHandedOver, $"استلم {LendingTimelineText.Units(e.Units)} ({e.Number}) — {period}",
            new { lendingId = e.LendingId, number = e.Number, memberId = e.MemberId, needLineId = e.NeedLineId, units = e.Units.Select(u => u.UnitNumber) },
            e.ByEmployeeId, e.OccurredAtUtc);

        if (e.NeedLineId is { } lineId)
        {
            Result<(NeedLine Line, Need Need)> loaded = await NeedWrites.LoadLineAsync(db, lineId, health: true, ct);
            if (loaded.IsFailure)
            {
                logger.LogWarning("LR: need line {LineId} of {Number} not found - status left alone", lineId, e.Number);
            }
            else if (loaded.Value.Line.Status is NeedLineStatus.Open or NeedLineStatus.Waiting)
            {
                (NeedLine line, Need need) = loaded.Value;
                NeedLineStatus to = line.Frequency == NeedFrequency.OneTime ? NeedLineStatus.Fulfilled : NeedLineStatus.InProgress;
                line.ChangeStatus(to, OrganizationCalendar.Today(timeProvider), $"إعارة {e.Number}");
                await NeedWrites.RecomputeAsync(db, need, ct);
                return;
            }
        }

        await db.SaveChangesAsync(ct);
    }
}

/// <summary>«تم تمديد LND_000012 حتى 01/03/2027» · «أصبحت LND_000012 مفتوحة حتى الإرجاع» · «تحدد موعد إرجاع LND_000012: …».</summary>
internal sealed class LendingPeriodChangedHandler(BeneficiariesDbContext db) : IIntegrationEventHandler<LendingPeriodChanged>
{
    public async Task HandleAsync(LendingPeriodChanged e, CancellationToken ct)
    {
        string text = e.ChangeType switch
        {
            "Extend" => $"تم تمديد {e.Number} حتى {LendingTimelineText.Date(e.NewDate)}",
            "ToOpen" => $"أصبحت {e.Number} مفتوحة حتى الإرجاع",
            _ => $"تحدد موعد إرجاع {e.Number}: {LendingTimelineText.Date(e.NewDate)}",
        };
        LendingTimelineText.Write(db, e.FamilyId, FamilyEventKind.LendingPeriodChanged, text,
            new { lendingId = e.LendingId, number = e.Number, change = e.ChangeType, oldDate = e.OldDate, newDate = e.NewDate }, e.ByEmployeeId, e.OccurredAtUtc);
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>«أعاد كرسي متحرك AST_000004 بحالة جيد (LRT_000007) — المدة 74 يومًا» · «أُبلغ عن فقد عكاز AST_000009 (LRT_…)».</summary>
internal sealed class LendingItemsReturnedHandler(BeneficiariesDbContext db) : IIntegrationEventHandler<LendingItemsReturned>
{
    public async Task HandleAsync(LendingItemsReturned e, CancellationToken ct)
    {
        IEnumerable<string> parts = e.Lines.Select(l => l.Outcome == "Lost"
            ? $"أُبلغ عن فقد {l.ProductNameAr} {l.UnitNumber}"
            : $"أعاد {l.ProductNameAr} {l.UnitNumber} بحالة {l.ConditionInAr}");
        string days = e.Lines.Count > 0 ? $" — المدة {e.Lines[0].DaysOut} يومًا" : "";
        string closed = e.LendingClosed ? $" · أُغلقت {e.LendingNumber}" : "";
        LendingTimelineText.Write(db, e.FamilyId, FamilyEventKind.LendingItemsReturned, $"{string.Join("، ", parts)} ({e.ReturnNumber}){days}{closed}",
            new
            {
                lendingId = e.LendingId,
                lendingNumber = e.LendingNumber,
                returnId = e.ReturnId,
                returnNumber = e.ReturnNumber,
                returnedOn = e.ReturnedOn,
                lines = e.Lines.Select(l => new { l.UnitNumber, l.ConditionIn, l.Outcome }),
                e.LendingClosed,
                e.ActualEndDate
            },
            e.ByEmployeeId, e.OccurredAtUtc);
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>«كُهِّن عكاز AST_000009 (RTR_000003)» - only a unit lost or damaged on this family's loan.</summary>
internal sealed class LentUnitRetiredHandler(BeneficiariesDbContext db) : IIntegrationEventHandler<LentUnitRetired>
{
    public async Task HandleAsync(LentUnitRetired e, CancellationToken ct)
    {
        LendingTimelineText.Write(db, e.FamilyId, FamilyEventKind.LentUnitRetired, $"كُهِّن {e.ProductNameAr} {e.UnitNumber} ({e.RetirementNumber})",
            new { unitId = e.UnitId, unitNumber = e.UnitNumber, retirementNumber = e.RetirementNumber, lendingNumber = e.LendingNumber, reason = e.Reason },
            null, e.OccurredAtUtc);
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>LR-FIX-1: «عُثر على عكاز AST_000009 (RTR_000003)» - a device lost on this family's loan came back.</summary>
internal sealed class LentUnitFoundHandler(BeneficiariesDbContext db) : IIntegrationEventHandler<LentUnitFound>
{
    public async Task HandleAsync(LentUnitFound e, CancellationToken ct)
    {
        LendingTimelineText.Write(db, e.FamilyId, FamilyEventKind.LentUnitFound, $"عُثر على {e.ProductNameAr} {e.UnitNumber} ({e.RetirementNumber})",
            new { unitId = e.UnitId, unitNumber = e.UnitNumber, retirementNumber = e.RetirementNumber, lendingNumber = e.LendingNumber },
            null, e.OccurredAtUtc);
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Owner review R6: an open lending followed the surviving household - a row on both families.</summary>
internal sealed class LendingMovedByMergeHandler(BeneficiariesDbContext db) : IIntegrationEventHandler<LendingMovedByMerge>
{
    public async Task HandleAsync(LendingMovedByMerge e, CancellationToken ct)
    {
        var payload = new { lendingId = e.LendingId, number = e.Number, from = e.FromFamilyId, to = e.ToFamilyId };
        LendingTimelineText.Write(db, e.ToFamilyId, FamilyEventKind.LendingMovedByMerge, $"انتقلت الإعارة {e.Number} إلى هذا المستفيد بالدمج", payload, null, e.OccurredAtUtc);
        LendingTimelineText.Write(db, e.FromFamilyId, FamilyEventKind.LendingMovedByMerge, $"انتقلت الإعارة {e.Number} إلى المستفيد الباقي بعد الدمج", payload, null, e.OccurredAtUtc);
        await db.SaveChangesAsync(ct);
    }
}
