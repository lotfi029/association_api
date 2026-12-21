using Beneficiaries.Domain.Errors;
using SharedKernel;

namespace Beneficiaries.Domain.Needs;

/// <summary>NWF (03-schema.md, D1-D25): one need of a family or of one of its people - ONE item with a type. It holds every
/// field its document needs, so «تنفيذ» is one press (D17/D23). Readiness («بيانات ناقصة») is <see cref="NeedReadiness"/>,
/// never enforced here: an incomplete need is saved (03 <c>CK_Needs_Kind_Shape</c>). The domain never throws (DR).</summary>
internal sealed class Need : Entity, IAuditable
{
    public const int NumberMax = 20;
    public const int DescriptionMax = 300;
    public const int ReceiverNameMax = 150;
    public const int ReceiverNationalIdMax = 20;
    public const int ReceiverPhoneMax = 30;
    public const int StatusReasonMax = 300;
    public const int DocTypeMax = 20;
    public const int DocNumberMax = 30;
    public const int NotesMax = 1000;

    private Need()
    {
    }

    public string Number { get; private set; } = null!;
    public Guid FamilyId { get; private set; }
    public Guid? BeneficiaryId { get; private set; }
    public Guid CategoryId { get; private set; }
    public NeedKind Kind { get; private set; }
    public Guid? ItemId { get; private set; }
    public decimal? Quantity { get; private set; }
    public decimal? Amount { get; private set; }
    public Guid? WarehouseId { get; private set; }
    public string? ReceiverName { get; private set; }
    public string? ReceiverNationalId { get; private set; }
    public string? ReceiverPhone { get; private set; }
    public NeedLendingPeriod? PeriodType { get; private set; }
    public Guid? AccountId { get; private set; }
    public Guid? FundId { get; private set; }
    public Guid? ExpenseCategoryId { get; private set; }
    public string? Description { get; private set; }
    public NeedPriority Priority { get; private set; } = NeedPriority.Normal;
    public DateOnly? NeededBy { get; private set; }
    public NeedStatus Status { get; private set; } = NeedStatus.Draft;
    public DateOnly StatusDate { get; private set; }
    public string? StatusReason { get; private set; }
    public string? CompletedByDocType { get; private set; }
    public Guid? CompletedByDocId { get; private set; }
    public string? CompletedByDocNumber { get; private set; }
    public string? Notes { get; private set; }
    public Guid CreatedByEmployeeId { get; private set; }

    /// <summary>D27: the family expense line this need was converted from; set only by «تحويل إلى احتياج», never by create or
    /// edit. SET NULL when the line is deleted; cleared when the need and its line end up in different families (FC-FIX-1).</summary>
    public Guid? SourceExpenseLineId { get; private set; }

    /// <summary>D28 «يكتمل عند اكتمال الاحتياج»: when this need becomes Completed, its source line becomes Completed too.</summary>
    public bool CompletesSourceExpense { get; private set; }

    public bool IsDraft => Status == NeedStatus.Draft;

    public bool IsInventory => Kind is NeedKind.Issue or NeedKind.Lending;

    public static Result<Need> Create(NeedCreation creation)
    {
        if (DomainErrors.Blank(creation.Number) || creation.Number.Length > NumberMax)
        {
            return DomainErrors.NumberRequired;
        }

        if (creation.FamilyId == Guid.Empty || creation.CreatedBy == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        var need = new Need
        {
            Number = creation.Number.Trim(),
            FamilyId = creation.FamilyId,
            CreatedByEmployeeId = creation.CreatedBy,
            StatusDate = creation.Today,
        };
        Result applied = need.Apply(creation.Fields);
        return applied.IsFailure ? applied.Error : need;
    }

    /// <summary>D26/D27: a Draft need converted from a family expense line - the same rules as <see cref="Create"/>, plus the
    /// link back to its line.</summary>
    public static Result<Need> CreateFromExpense(NeedCreation creation, Guid expenseLineId, bool completesExpense)
    {
        if (expenseLineId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        Result<Need> created = Create(creation);
        if (created.IsSuccess)
        {
            created.Value!.SourceExpenseLineId = expenseLineId;
            created.Value.CompletesSourceExpense = completesExpense;
        }

        return created;
    }

    /// <summary>FC-FIX-1: a link never points into another family - a move that separates the need from its line drops it.</summary>
    public void DetachSourceExpense()
    {
        if (SourceExpenseLineId is null)
        {
            return;
        }

        SourceExpenseLineId = null;
        CompletesSourceExpense = false;
        Touch();
    }

    /// <summary>D15: a Draft need changes in every field; a final one only in its notes - any other difference is
    /// <c>Need.NotDraft</c>.</summary>
    public Result Edit(NeedFields fields)
    {
        if (IsDraft)
        {
            return Apply(fields);
        }

        return SameExceptNotes(fields) ? SetNotes(fields.Notes) : NeedErrors.NotDraft;
    }

    public Result SetNotes(string? notes)
    {
        if (notes is { Length: > NotesMax })
        {
            return DomainErrors.ValueOutOfRange;
        }

        Notes = Clean(notes);
        Touch();
        return Result.Success();
    }

    /// <summary>D11: by hand, from Draft only, with a reason (Q6: no reopen - add a new need instead).</summary>
    public Result Cancel(string reason, DateOnly date)
    {
        if (!IsDraft)
        {
            return NeedErrors.NotDraft;
        }

        if (DomainErrors.Blank(reason) || reason.Trim().Length > StatusReasonMax)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return SetStatus(NeedStatus.Cancelled, date, reason);
    }

    /// <summary>D12: the document is finished (issue submitted, lending handed over, expense posted) - Draft → Completed.</summary>
    public Result Complete(NeedDocumentLink document, DateOnly date)
    {
        if (!IsDraft)
        {
            return NeedErrors.NotDraft;
        }

        Result fits = Fits(document);
        if (fits.IsFailure)
        {
            return fits;
        }

        Record(document);
        return SetStatus(NeedStatus.Completed, date, null);
    }

    /// <summary>D11: the finished operation was undone (stock issue cancelled, expense reversed) - Completed → Reversed. A
    /// Draft need (its Completed event not handled yet) records the document and goes straight to Reversed, so the late
    /// Completed finds a final need and is skipped - no retry, no throw (owner review of the N1 plan).</summary>
    public Result Reverse(NeedDocumentLink document, string? reason, DateOnly date)
    {
        if (Kind == NeedKind.Lending)
        {
            return NeedErrors.KindMismatch;
        }

        bool completedByIt = Status == NeedStatus.Completed && CompletedByDocId == document.DocId;
        if (!IsDraft && !completedByIt)
        {
            return NeedErrors.NotDraft;
        }

        Result fits = Fits(document);
        if (fits.IsFailure)
        {
            return fits;
        }

        Record(document);
        return SetStatus(NeedStatus.Reversed, date, reason);
    }

    /// <summary>D11: a lending need whose devices all came back - Completed → Returned.</summary>
    public Result MarkReturned(Guid lendingId, DateOnly date)
    {
        if (Kind != NeedKind.Lending)
        {
            return NeedErrors.KindMismatch;
        }

        return Status == NeedStatus.Completed && CompletedByDocId == lendingId
            ? SetStatus(NeedStatus.Returned, date, null)
            : NeedErrors.NotDraft;
    }

    /// <summary>06 "Moves and merges": only a Draft need follows its family or person; a final need stays with the family the
    /// document finished it for.</summary>
    public Result MoveToFamily(Guid familyId)
    {
        if (!IsDraft)
        {
            return NeedErrors.NotDraft;
        }

        FamilyId = familyId;
        Touch();
        return Result.Success();
    }

    private Result Apply(NeedFields f)
    {
        Result valid = NeedShape.Check(f);
        if (valid.IsFailure)
        {
            return valid;
        }

        BeneficiaryId = f.BeneficiaryId;
        CategoryId = f.CategoryId;
        Kind = f.Kind;
        ApplyStock(f.Kind == NeedKind.Finance ? null : f.Stock, f.Kind == NeedKind.Lending);
        ApplyMoney(f.Kind == NeedKind.Finance ? f.Money : null);
        Description = Clean(f.Description);
        Priority = f.Priority;
        NeededBy = f.NeededBy;
        Notes = Clean(f.Notes);
        Touch();
        return Result.Success();
    }

    private void ApplyStock(NeedStockFields? stock, bool lending)
    {
        ItemId = stock?.ItemId;
        Quantity = stock?.Quantity;
        WarehouseId = stock?.WarehouseId;
        NeedReceiver? receiver = lending ? stock?.Receiver : null; // 03: receiver and period belong to a lending only
        ReceiverName = Clean(receiver?.Name);
        ReceiverNationalId = Clean(receiver?.NationalId);
        ReceiverPhone = Clean(receiver?.Phone);
        PeriodType = lending ? stock?.Period ?? NeedLendingPeriod.Open : null;
    }

    private void ApplyMoney(NeedMoneyFields? money)
    {
        Amount = money?.Amount;
        AccountId = money?.AccountId;
        FundId = money?.AccountId is null ? null : money.FundId;
        ExpenseCategoryId = money?.ExpenseCategoryId;
    }

    private bool SameExceptNotes(NeedFields f) =>
        f.BeneficiaryId == BeneficiaryId && f.CategoryId == CategoryId && f.Kind == Kind
        && f.Stock?.ItemId == ItemId && f.Stock?.Quantity == Quantity && f.Stock?.WarehouseId == WarehouseId
        && f.Money?.Amount == Amount && f.Money?.AccountId == AccountId && f.Money?.ExpenseCategoryId == ExpenseCategoryId
        && Clean(f.Description) == Description && f.Priority == Priority && f.NeededBy == NeededBy
        && (Kind != NeedKind.Lending || SameReceiver(f.Stock));

    private bool SameReceiver(NeedStockFields? stock) =>
        Clean(stock?.Receiver?.Name) == ReceiverName && Clean(stock?.Receiver?.NationalId) == ReceiverNationalId
        && Clean(stock?.Receiver?.Phone) == ReceiverPhone && (stock?.Period ?? NeedLendingPeriod.Open) == PeriodType;

    private Result Fits(NeedDocumentLink document)
    {
        if (document.DocId == Guid.Empty || DomainErrors.Blank(document.DocNumber) || document.DocNumber.Length > DocNumberMax)
        {
            return DomainErrors.IdRequired;
        }

        return NeedDocTypeRules.Fits(Kind, document.DocType) ? Result.Success() : NeedErrors.KindMismatch;
    }

    private void Record(NeedDocumentLink document)
    {
        CompletedByDocType = document.DocType;
        CompletedByDocId = document.DocId;
        CompletedByDocNumber = document.DocNumber;
    }

    private Result SetStatus(NeedStatus status, DateOnly date, string? reason)
    {
        Status = status;
        StatusDate = date;
        StatusReason = Clean(reason) is { } r && r.Length > StatusReasonMax ? r[..StatusReasonMax] : Clean(reason);
        Touch();
        return Result.Success();
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
