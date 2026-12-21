using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain.Needs;

namespace Beneficiaries.Domain.Tests;

/// <summary>NWF N1: the readiness list («بيانات ناقصة», D23/D24) and the document-type rule.</summary>
public sealed class NeedReadinessTests
{
    [Fact]
    public void A_complete_issue_need_is_ready() =>
        Assert.Empty(NeedReadiness.Missing(NeedTests.Created(NeedTests.Issue())));

    [Fact]
    public void An_inventory_need_without_warehouse_misses_it()
    {
        Assert.Equal([NeedReadiness.WarehouseAr], NeedReadiness.Missing(NeedKind.Issue, null, null, null, null));
        Assert.Equal([NeedReadiness.WarehouseAr, NeedReadiness.ReceiverAr], NeedReadiness.Missing(NeedKind.Lending, null, " ", null, null));
    }

    [Fact]
    public void A_finance_need_misses_account_then_expense_category()
    {
        Assert.Equal([NeedReadiness.AccountAr, NeedReadiness.ExpenseCategoryAr], NeedReadiness.Missing(NeedKind.Finance, null, null, null, null));
        Assert.Empty(NeedReadiness.Missing(NeedKind.Finance, null, null, Guid.CreateVersion7(), Guid.CreateVersion7()));
    }

    [Fact]
    public void A_finance_need_ignores_warehouse_and_receiver() =>
        Assert.DoesNotContain(NeedReadiness.WarehouseAr, NeedReadiness.Missing(NeedKind.Finance, null, null, Guid.CreateVersion7(), null));

    [Fact]
    public void Incomplete_tag_is_for_drafts_with_missing_fields_only()
    {
        Assert.True(NeedReadiness.Incomplete(true, [NeedReadiness.WarehouseAr]));
        Assert.False(NeedReadiness.Incomplete(true, []));
        Assert.False(NeedReadiness.Incomplete(false, [NeedReadiness.WarehouseAr]));
    }

    [Fact]
    public void Document_types_match_the_contract_names()
    {
        // The events carry NeedDocTypes; the domain matches them by NeedDocTypeRules.
        Assert.Equal(NeedDocTypes.StockIssue, NeedDocTypeRules.StockIssue);
        Assert.Equal(NeedDocTypes.Lending, NeedDocTypeRules.Lending);
        Assert.Equal(NeedDocTypes.Expense, NeedDocTypeRules.Expense);
    }

    [Theory]
    [InlineData(1, NeedDocTypes.StockIssue, true)]
    [InlineData(2, NeedDocTypes.Lending, true)]
    [InlineData(3, NeedDocTypes.Expense, true)]
    [InlineData(1, NeedDocTypes.Lending, false)]
    [InlineData(3, NeedDocTypes.StockIssue, false)]
    [InlineData(2, "Other", false)]
    public void Each_kind_fits_one_document_type(byte kind, string docType, bool fits) =>
        Assert.Equal(fits, NeedDocTypeRules.Fits((NeedKind)kind, docType)); // 1 Issue, 2 Lending, 3 Finance (NeedKind is internal)
}
