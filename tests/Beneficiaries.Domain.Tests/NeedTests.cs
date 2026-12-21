using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using SharedKernel;

namespace Beneficiaries.Domain.Tests;

/// <summary>NWF N1: every <see cref="Need"/> factory and mutator branch (03-schema.md, D11-D15, owner review of the N1
/// plan for the out-of-order events).</summary>
public sealed class NeedTests
{
    private static readonly DateOnly Today = new(2026, 12, 20);
    private static readonly Guid Family = Guid.CreateVersion7();
    private static readonly Guid Employee = Guid.CreateVersion7();
    private static readonly Guid Category = Guid.CreateVersion7();
    private static readonly Guid Item = Guid.CreateVersion7();
    private static readonly Guid Warehouse = Guid.CreateVersion7();
    private static readonly Guid Account = Guid.CreateVersion7();
    private static readonly Guid Fund = Guid.CreateVersion7();
    private static readonly Guid Expense = Guid.CreateVersion7();

    [Fact]
    public void Create_issue_need_starts_as_draft_on_today()
    {
        Need need = Created(Issue());

        Assert.Equal(NeedStatus.Draft, need.Status);
        Assert.Equal(Today, need.StatusDate);
        Assert.Equal(NeedKind.Issue, need.Kind);
        Assert.Equal("NED-2026-000001", need.Number);
        Assert.Equal(Warehouse, need.WarehouseId);
        Assert.Null(need.ReceiverName);
        Assert.Null(need.PeriodType);
        Assert.Null(need.Amount);
    }

    [Fact]
    public void Create_lending_need_keeps_receiver_and_defaults_period_to_open()
    {
        Need need = Created(Lending(receiver: new NeedReceiver(" رب الأسرة ", "28904100185834", null)));

        Assert.Equal("رب الأسرة", need.ReceiverName);
        Assert.Equal(NeedLendingPeriod.Open, need.PeriodType);
    }

    [Fact]
    public void Create_finance_need_copies_fund_only_with_an_account()
    {
        Need withAccount = Created(Finance(100m));
        Need withoutAccount = Created(Finance(100m, withAccount: false));

        Assert.Equal(Fund, withAccount.FundId);
        Assert.Null(withoutAccount.FundId);
        Assert.Null(withAccount.ItemId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("NED-2026-000000000001")]
    public void Create_refuses_a_bad_number(string number) =>
        AssertError(Need.Create(new NeedCreation(number, Family, Employee, Issue(), Today)), DomainErrors.NumberRequired);

    [Fact]
    public void Create_refuses_empty_ids()
    {
        AssertError(Need.Create(new NeedCreation("NED-2026-000001", Guid.Empty, Employee, Issue(), Today)), DomainErrors.IdRequired);
        AssertError(Need.Create(new NeedCreation("NED-2026-000001", Family, Guid.Empty, Issue(), Today)), DomainErrors.IdRequired);
    }

    [Fact]
    public void Create_inventory_need_without_item_is_item_required()
    {
        NeedFields fields = Issue() with { Stock = null };
        AssertError(Need.Create(new NeedCreation("NED-2026-000001", Family, Employee, fields, Today)), NeedErrors.ItemRequired);
    }

    [Fact]
    public void Create_finance_need_without_money_is_amount_required()
    {
        NeedFields fields = Finance(10m) with { Money = null };
        AssertError(Need.Create(new NeedCreation("NED-2026-000001", Family, Employee, fields, Today)), NeedErrors.AmountRequired);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1.5)]
    public void Create_lending_quantity_must_be_a_whole_positive_number(double quantity) =>
        AssertError(Need.Create(new NeedCreation("NED-2026-000001", Family, Employee, Lending((decimal)quantity), Today)), DomainErrors.ValueOutOfRange);

    [Fact]
    public void Create_issue_quantity_may_be_fractional_unless_the_unit_is_whole()
    {
        Assert.True(Need.Create(new NeedCreation("NED-2026-000001", Family, Employee, Issue(1.25m), Today)).IsSuccess);
        AssertError(Need.Create(new NeedCreation("NED-2026-000001", Family, Employee, Issue(1.25m, wholeOnly: true), Today)), DomainErrors.ValueOutOfRange);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10.005)]
    public void Create_finance_amount_must_be_positive_with_two_decimals(double amount) =>
        AssertError(Need.Create(new NeedCreation("NED-2026-000001", Family, Employee, Finance((decimal)amount), Today)), DomainErrors.ValueOutOfRange);

    [Fact]
    public void Create_refuses_too_long_text()
    {
        NeedFields fields = Issue() with { Description = new string('x', Need.DescriptionMax + 1) };
        AssertError(Need.Create(new NeedCreation("NED-2026-000001", Family, Employee, fields, Today)), DomainErrors.ValueOutOfRange);
    }

    [Fact]
    public void Edit_a_draft_changes_every_field_including_the_kind()
    {
        Need need = Created(Issue());

        Assert.True(need.Edit(Finance(250m)).IsSuccess);

        Assert.Equal(NeedKind.Finance, need.Kind);
        Assert.Equal(250m, need.Amount);
        Assert.Null(need.ItemId);
        Assert.Null(need.WarehouseId);
    }

    [Fact]
    public void Edit_a_final_need_changes_its_notes_only()
    {
        Need need = Completed(Issue(), NeedDocTypeRules.StockIssue);

        Assert.True(need.Edit(Issue() with { Notes = "ملاحظة" }).IsSuccess);
        Assert.Equal("ملاحظة", need.Notes);
        AssertError(need.Edit(Issue(3m)), NeedErrors.NotDraft);
    }

    [Fact]
    public void SetNotes_works_in_any_status_and_clears_blank()
    {
        Need need = Completed(Issue(), NeedDocTypeRules.StockIssue);

        Assert.True(need.SetNotes("  ").IsSuccess);
        Assert.Null(need.Notes);
        AssertError(need.SetNotes(new string('x', Need.NotesMax + 1)), DomainErrors.ValueOutOfRange);
    }

    [Fact]
    public void Cancel_needs_a_reason_and_a_draft()
    {
        Need need = Created(Issue());

        AssertError(need.Cancel(" ", Today), DomainErrors.ValueOutOfRange);
        Assert.True(need.Cancel("لم يعد مطلوبًا", Today).IsSuccess);
        Assert.Equal(NeedStatus.Cancelled, need.Status);
        Assert.Equal("لم يعد مطلوبًا", need.StatusReason);
        AssertError(need.Cancel("مرة ثانية", Today), NeedErrors.NotDraft);
    }

    [Fact]
    public void Complete_records_the_document_once()
    {
        Need need = Created(Issue());
        NeedDocumentLink doc = Doc(NeedDocTypeRules.StockIssue);

        Assert.True(need.Complete(doc, Today).IsSuccess);
        Assert.Equal(NeedStatus.Completed, need.Status);
        Assert.Equal(doc.DocId, need.CompletedByDocId);
        Assert.Equal(doc.DocNumber, need.CompletedByDocNumber);
        AssertError(need.Complete(doc, Today), NeedErrors.NotDraft);
    }

    [Theory]
    [InlineData(NeedDocTypeRules.Lending)]
    [InlineData(NeedDocTypeRules.Expense)]
    public void Complete_refuses_a_document_of_another_kind(string docType) =>
        AssertError(Created(Issue()).Complete(Doc(docType), Today), NeedErrors.KindMismatch);

    [Fact]
    public void Complete_refuses_an_empty_document()
    {
        Need need = Created(Issue());

        AssertError(need.Complete(new NeedDocumentLink(NeedDocTypeRules.StockIssue, Guid.Empty, "X"), Today), DomainErrors.IdRequired);
        AssertError(need.Complete(new NeedDocumentLink(NeedDocTypeRules.StockIssue, Guid.CreateVersion7(), " "), Today), DomainErrors.IdRequired);
    }

    [Fact]
    public void Reverse_a_completed_need_by_its_own_document()
    {
        Need need = Created(Finance(100m));
        NeedDocumentLink doc = Doc(NeedDocTypeRules.Expense);
        Assert.True(need.Complete(doc, Today).IsSuccess);

        AssertError(need.Reverse(Doc(NeedDocTypeRules.Expense), "عكس", Today), NeedErrors.NotDraft);
        Assert.True(need.Reverse(doc, "REV-1 — عكس", Today).IsSuccess);

        Assert.Equal(NeedStatus.Reversed, need.Status);
        Assert.Equal("REV-1 — عكس", need.StatusReason);
    }

    [Fact]
    public void Reverse_before_complete_goes_straight_to_reversed_and_the_late_complete_is_refused()
    {
        Need need = Created(Finance(100m));
        NeedDocumentLink doc = Doc(NeedDocTypeRules.Expense);

        Assert.True(need.Reverse(doc, "عكس", Today).IsSuccess);
        Assert.Equal(NeedStatus.Reversed, need.Status);
        Assert.Equal(doc.DocNumber, need.CompletedByDocNumber);
        AssertError(need.Complete(doc, Today), NeedErrors.NotDraft);
    }

    [Fact]
    public void Reverse_clips_a_long_reason()
    {
        Need need = Created(Finance(100m));

        Assert.True(need.Reverse(Doc(NeedDocTypeRules.Expense), new string('x', 400), Today).IsSuccess);
        Assert.Equal(Need.StatusReasonMax, need.StatusReason!.Length);
    }

    [Fact]
    public void Reverse_never_applies_to_a_lending_need() =>
        AssertError(Created(Lending()).Reverse(Doc(NeedDocTypeRules.Lending), "عكس", Today), NeedErrors.KindMismatch);

    [Fact]
    public void MarkReturned_needs_a_completed_lending_by_the_same_lending()
    {
        Need need = Created(Lending());
        NeedDocumentLink doc = Doc(NeedDocTypeRules.Lending);

        AssertError(need.MarkReturned(doc.DocId, Today), NeedErrors.NotDraft);
        Assert.True(need.Complete(doc, Today).IsSuccess);
        AssertError(need.MarkReturned(Guid.CreateVersion7(), Today), NeedErrors.NotDraft);
        Assert.True(need.MarkReturned(doc.DocId, Today).IsSuccess);
        Assert.Equal(NeedStatus.Returned, need.Status);
    }

    [Fact]
    public void MarkReturned_refuses_a_non_lending_need() =>
        AssertError(Created(Issue()).MarkReturned(Guid.CreateVersion7(), Today), NeedErrors.KindMismatch);

    [Fact]
    public void MoveToFamily_moves_a_draft_only()
    {
        var target = Guid.CreateVersion7();
        Need draft = Created(Issue());
        Need final = Completed(Issue(), NeedDocTypeRules.StockIssue);

        Assert.True(draft.MoveToFamily(target).IsSuccess);
        Assert.Equal(target, draft.FamilyId);
        AssertError(final.MoveToFamily(target), NeedErrors.NotDraft);
        Assert.Equal(Family, final.FamilyId);
    }

    internal static NeedFields Issue(decimal quantity = 2m, bool wholeOnly = false, Guid? warehouse = null) =>
        new(null, Category, NeedKind.Issue, new NeedStockFields(Item, quantity, wholeOnly, warehouse ?? Warehouse, null, NeedLendingPeriod.Open),
            null, null, NeedPriority.Normal, null, null);

    internal static NeedFields Lending(decimal quantity = 1m, NeedReceiver? receiver = null) =>
        new(null, Category, NeedKind.Lending, new NeedStockFields(Item, quantity, true, Warehouse, receiver ?? new NeedReceiver("رب", null, null), NeedLendingPeriod.Open),
            null, null, NeedPriority.Normal, null, null);

    internal static NeedFields Finance(decimal amount, bool withAccount = true) =>
        new(null, Category, NeedKind.Finance, null, new NeedMoneyFields(amount, withAccount ? Account : null, Fund, Expense),
            null, NeedPriority.Urgent, null, null);

    internal static Need Created(NeedFields fields)
    {
        Result<Need> result = Need.Create(new NeedCreation("NED-2026-000001", Family, Employee, fields, Today));
        Assert.True(result.IsSuccess, result.Error.Code);
        return result.Value!;
    }

    private static Need Completed(NeedFields fields, string docType)
    {
        Need need = Created(fields);
        Assert.True(need.Complete(Doc(docType), Today).IsSuccess);
        return need;
    }

    private static NeedDocumentLink Doc(string docType) => new(docType, Guid.CreateVersion7(), $"DOC-{Guid.CreateVersion7():N}"[..20]);

    private static void AssertError(Result result, Error expected)
    {
        Assert.True(result.IsFailure);
        Assert.Equal(expected.Code, result.Error.Code);
    }
}
