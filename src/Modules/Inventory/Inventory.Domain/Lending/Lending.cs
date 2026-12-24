using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Lending;

/// <summary>
/// LR (plan §4.2) «الإعارة», <c>LND_000001</c>. A loan of one or more units to a household (D2: household + optional member
/// + optional need line - bare Guids into <c>ben</c>, no FK). Period (D4b): Fixed with an expected return date, or Open.
/// <see cref="ActualEndDate"/> is set by the return that closes the last open line. <see cref="IsHistorical"/> (owner review
/// R2) records a loan that happened before the system: past dates allowed, pledge optional.
/// </summary>
internal sealed class Lending : Entity, IAuditable
{
    public const int PurposeMax = 500;

    private Lending()
    {
    }

    public string Number { get; private set; } = null!;
    public Guid FamilyId { get; private set; }
    public Guid? BeneficiaryId { get; private set; }
    /// <summary>NWF: the pre-NWF need line; cleared by the migration and no longer written (03-schema).</summary>
    public Guid? NeedLineId { get; private set; }

    /// <summary>NWF (03-schema): the family need this lending supplies (a Lending-kind need). Set only by
    /// <see cref="ForNeed"/>; one live (not Cancelled) lending per need (partial unique index).</summary>
    public Guid? NeedId { get; private set; }

    /// <summary>NWF: the purpose is health data (the lending pointed at a sensitive need line before NWF). Set by the migration
    /// and by <see cref="ForNeed"/>; <c>LendingPurpose</c> hides the purpose (and the pledge) without Members.Health (LR-FIX-1/2, D15),
    /// and the family's own pages leave the whole lending out.</summary>
    public bool PurposeIsSensitive { get; private set; }
    public Guid WarehouseId { get; private set; }
    public string Purpose { get; private set; } = null!;
    public LendingPeriodType PeriodType { get; private set; }
    public DateOnly LentOn { get; private set; }
    public DateOnly? ExpectedReturnDate { get; private set; }
    public DateOnly? ActualEndDate { get; private set; }
    public LendingStatus Status { get; private set; }
    public string ReceiverName { get; private set; } = null!;
    public string? ReceiverNationalId { get; private set; }
    public string? ReceiverPhone { get; private set; }
    public Guid? PledgeAttachmentId { get; private set; }
    public Guid CreatedByEmployeeId { get; private set; }
    public Guid? HandedOverByEmployeeId { get; private set; }
    public DateTime? HandedOverAtUtc { get; private set; }
    public string? CancelReason { get; private set; }
    public bool IsHistorical { get; private set; }

    /// <summary>LR-FIX-1 «قرض قائم»: an opening loan - the units were created on loan, no stock ever left a warehouse.</summary>
    public bool IsOpening { get; private set; }

    /// <summary>Owner review R6: the household this open loan belonged to before a merge moved it to the survivor.</summary>
    public Guid? MergedFromFamilyId { get; private set; }

    public string? Notes { get; private set; }

    /// <summary>D4b: Fixed needs a date on or after <paramref name="lentOn"/>; Open must have none.</summary>
    public static bool PeriodIsValid(LendingPeriodType type, DateOnly lentOn, DateOnly? expected) => type switch
    {
        LendingPeriodType.Fixed => expected is { } date && date >= lentOn,
        LendingPeriodType.Open => expected is null,
        _ => false,
    };

    public static Result<Lending> Create(
        string number, Guid familyId, Guid? beneficiaryId, Guid warehouseId, string purpose,
        LendingPeriodType periodType, DateOnly lentOn, DateOnly? expectedReturnDate, string receiverName,
        string? receiverNationalId, string? receiverPhone, bool isHistorical, string? notes, Guid createdByEmployeeId)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (familyId == Guid.Empty || warehouseId == Guid.Empty || createdByEmployeeId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (DomainErrors.Blank(purpose) || purpose.Length > PurposeMax)
        {
            return DomainErrors.ValueRequired;
        }

        if (DomainErrors.Blank(receiverName))
        {
            return DomainErrors.NameRequired;
        }

        if (!PeriodIsValid(periodType, lentOn, expectedReturnDate))
        {
            return LendingErrors.InvalidPeriod;
        }

        return new Lending
        {
            Number = number,
            FamilyId = familyId,
            BeneficiaryId = beneficiaryId,
            WarehouseId = warehouseId,
            Purpose = purpose.Trim(),
            PeriodType = periodType,
            LentOn = lentOn,
            ExpectedReturnDate = expectedReturnDate,
            Status = LendingStatus.Draft,
            ReceiverName = receiverName.Trim(),
            ReceiverNationalId = receiverNationalId,
            ReceiverPhone = receiverPhone,
            IsHistorical = isHistorical,
            Notes = notes,
            CreatedByEmployeeId = createdByEmployeeId,
        };
    }

    /// <summary>NWF (D23): a lending made by the «تنفيذ» press for one need - the same rules as <see cref="Create"/>.
    /// <paramref name="purposeIsSensitive"/>: the need is health data, see <see cref="PurposeIsSensitive"/>.</summary>
    public static Result<Lending> ForNeed(
        Guid needId, bool purposeIsSensitive, string number, Guid familyId, Guid? beneficiaryId, Guid warehouseId, string purpose,
        LendingPeriodType periodType, DateOnly lentOn, DateOnly? expectedReturnDate, string receiverName,
        string? receiverNationalId, string? receiverPhone, Guid createdByEmployeeId)
    {
        if (needId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        Result<Lending> created = Create(
            number, familyId, beneficiaryId, warehouseId, purpose, periodType, lentOn, expectedReturnDate, receiverName,
            receiverNationalId, receiverPhone, isHistorical: false, notes: null, createdByEmployeeId);
        if (created.IsFailure)
        {
            return created;
        }

        created.Value!.NeedId = needId;
        created.Value.PurposeIsSensitive = purposeIsSensitive;
        return created;
    }

    public Result UpdateDraft(
        Guid? beneficiaryId, string purpose, LendingPeriodType periodType, DateOnly lentOn,
        DateOnly? expectedReturnDate, string receiverName, string? receiverNationalId, string? receiverPhone, string? notes)
    {
        if (Status != LendingStatus.Draft)
        {
            return LendingErrors.NotDraft;
        }

        if (DomainErrors.Blank(purpose) || purpose.Length > PurposeMax)
        {
            return DomainErrors.ValueRequired;
        }

        if (DomainErrors.Blank(receiverName))
        {
            return DomainErrors.NameRequired;
        }

        if (!PeriodIsValid(periodType, lentOn, expectedReturnDate))
        {
            return LendingErrors.InvalidPeriod;
        }

        BeneficiaryId = beneficiaryId;
        Purpose = purpose.Trim();
        PeriodType = periodType;
        LentOn = lentOn;
        ExpectedReturnDate = expectedReturnDate;
        ReceiverName = receiverName.Trim();
        ReceiverNationalId = receiverNationalId;
        ReceiverPhone = receiverPhone;
        Notes = notes;
        Touch();
        return Result.Success();
    }

    public void MarkLinesChanged() => Touch();

    /// <summary>The signed pledge - in the Draft before handover, or later (a historical lending, a re-scan).</summary>
    public Result AttachPledge(Guid attachmentId)
    {
        if (Status == LendingStatus.Cancelled)
        {
            return LendingErrors.NotDraft;
        }

        PledgeAttachmentId = attachmentId;
        Touch();
        return Result.Success();
    }

    /// <summary>R2: <paramref name="lentOn"/> is the real handover date (validated by the caller: ≤ today, ≥ the units'
    /// acquisition dates; a past expected date only for a historical loan).</summary>
    public Result HandOver(DateOnly lentOn, Guid employeeId, DateTime atUtc)
    {
        if (Status != LendingStatus.Draft)
        {
            return LendingErrors.NotDraft;
        }

        if (!PeriodIsValid(PeriodType, lentOn, ExpectedReturnDate))
        {
            return LendingErrors.InvalidPeriod;
        }

        LentOn = lentOn;
        Status = LendingStatus.Active;
        HandedOverByEmployeeId = employeeId;
        HandedOverAtUtc = atUtc;
        Touch();
        return Result.Success();
    }

    /// <summary>LR-FIX-1: marks a historical Draft as an opening loan (before <see cref="HandOver"/>).</summary>
    public Result MarkOpening()
    {
        if (Status != LendingStatus.Draft || !IsHistorical)
        {
            return LendingErrors.NotDraft;
        }

        IsOpening = true;
        return Result.Success();
    }

    public Result Cancel(string reason)
    {
        if (Status != LendingStatus.Draft)
        {
            return LendingErrors.NotDraft;
        }

        if (DomainErrors.Blank(reason))
        {
            return DomainErrors.ValueRequired;
        }

        Status = LendingStatus.Cancelled;
        CancelReason = reason.Trim();
        Touch();
        return Result.Success();
    }

    public bool IsOut => Status is LendingStatus.Active or LendingStatus.PartiallyReturned;

    /// <summary>D9: the three period changes; the caller records the history row.</summary>
    public Result ChangePeriod(PeriodChangeType change, DateOnly? newDate, DateOnly today)
    {
        if (!IsOut)
        {
            return LendingErrors.InvalidPeriodChange;
        }

        switch (change)
        {
            case PeriodChangeType.Extend:
                if (PeriodType != LendingPeriodType.Fixed || newDate is not { } extended || extended <= ExpectedReturnDate!.Value)
                {
                    return LendingErrors.InvalidPeriodChange;
                }

                ExpectedReturnDate = extended;
                break;
            case PeriodChangeType.ToOpen:
                if (PeriodType != LendingPeriodType.Fixed || newDate is not null)
                {
                    return LendingErrors.InvalidPeriodChange;
                }

                PeriodType = LendingPeriodType.Open;
                ExpectedReturnDate = null;
                break;
            case PeriodChangeType.SetEndDate:
                if (PeriodType != LendingPeriodType.Open || newDate is not { } end || end < today || end < LentOn)
                {
                    return LendingErrors.InvalidPeriodChange;
                }

                PeriodType = LendingPeriodType.Fixed;
                ExpectedReturnDate = end;
                break;
            default:
                return LendingErrors.InvalidPeriodChange;
        }

        Touch();
        return Result.Success();
    }

    /// <summary>After a return: Returned when no line stays open (with <see cref="ActualEndDate"/>), else PartiallyReturned.</summary>
    public Result ApplyReturn(bool anyOpenLeft, DateOnly returnedOn)
    {
        if (!IsOut)
        {
            return LendingErrors.NotActive;
        }

        if (anyOpenLeft)
        {
            Status = LendingStatus.PartiallyReturned;
        }
        else
        {
            Status = LendingStatus.Returned;
            ActualEndDate = returnedOn;
        }

        Touch();
        return Result.Success();
    }

    /// <summary>R6: an open loan follows the surviving household of a merge.</summary>
    public void MoveToFamily(Guid survivorFamilyId)
    {
        MergedFromFamilyId ??= FamilyId;
        FamilyId = survivorFamilyId;
        Touch();
    }
}

/// <summary>One unit on a lending. <see cref="HandedOverAtUtc"/> marks it live (D-L9: the open-unit unique index covers only
/// handed-over, unclosed lines). <see cref="ReturnedOn"/> = the line's actual end date.</summary>
internal sealed class LendingItem : Entity, IAuditable
{
    private LendingItem()
    {
    }

    public Guid LendingId { get; private set; }
    public Guid UnitId { get; private set; }
    public UnitCondition ConditionOut { get; private set; }
    public string? NotesOut { get; private set; }
    public DateTime? HandedOverAtUtc { get; private set; }
    public DateOnly? ReturnedOn { get; private set; }
    public DateTime? ClosedAtUtc { get; private set; }
    public LendingItemOutcome? Outcome { get; private set; }
    public Guid? ReturnId { get; private set; }

    public bool IsOpen => HandedOverAtUtc is not null && ClosedAtUtc is null;

    public static Result<LendingItem> Create(Guid lendingId, Guid unitId, UnitCondition conditionOut, string? notesOut)
    {
        if (lendingId == Guid.Empty || unitId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (!Enum.IsDefined(conditionOut))
        {
            return DomainErrors.ValueInvalid;
        }

        return new LendingItem { LendingId = lendingId, UnitId = unitId, ConditionOut = conditionOut, NotesOut = notesOut };
    }

    public void MarkHandedOver(UnitCondition conditionOut, DateTime atUtc)
    {
        ConditionOut = conditionOut;
        HandedOverAtUtc = atUtc;
    }

    public Result Close(LendingItemOutcome outcome, DateOnly? returnedOn, Guid? returnId, DateTime atUtc)
    {
        if (ClosedAtUtc is not null)
        {
            return LendingReturnErrors.LineNotOpen;
        }

        Outcome = outcome;
        ReturnedOn = returnedOn;
        ReturnId = returnId;
        ClosedAtUtc = atUtc;
        return Result.Success();
    }
}

/// <summary>D9 «تعديلات المدة»: insert-only history of period changes (trigger + REVOKE, like the unit events).</summary>
internal sealed class LendingPeriodChange
{
    public const int ReasonMax = 500;

    private LendingPeriodChange()
    {
    }

    public Guid Id { get; private set; }
    public Guid LendingId { get; private set; }
    public PeriodChangeType ChangeType { get; private set; }
    public LendingPeriodType OldPeriodType { get; private set; }
    public DateOnly? OldDate { get; private set; }
    public LendingPeriodType NewPeriodType { get; private set; }
    public DateOnly? NewDate { get; private set; }
    public string Reason { get; private set; } = null!;
    public Guid ByEmployeeId { get; private set; }
    public DateTime AtUtc { get; private set; }

    public static Result<LendingPeriodChange> Record(
        Guid lendingId, PeriodChangeType changeType, LendingPeriodType oldType, DateOnly? oldDate, LendingPeriodType newType,
        DateOnly? newDate, string reason, Guid byEmployeeId, DateTime atUtc)
    {
        if (lendingId == Guid.Empty || byEmployeeId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (DomainErrors.Blank(reason) || reason.Length > ReasonMax)
        {
            return DomainErrors.ValueRequired;
        }

        return new LendingPeriodChange
        {
            Id = Guid.CreateVersion7(),
            LendingId = lendingId,
            ChangeType = changeType,
            OldPeriodType = oldType,
            OldDate = oldDate,
            NewPeriodType = newType,
            NewDate = newDate,
            Reason = reason.Trim(),
            ByEmployeeId = byEmployeeId,
            AtUtc = atUtc,
        };
    }
}
