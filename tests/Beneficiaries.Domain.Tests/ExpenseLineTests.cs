using Beneficiaries.Domain.CaseData;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using SharedKernel;

namespace Beneficiaries.Domain.Tests;

/// <summary>NWF N1b (D26-D29): the expense line's status and a need made from an expense line.</summary>
public sealed class ExpenseLineTests
{
    private static readonly DateOnly Today = new(2026, 12, 21);
    private static readonly Guid Family = Guid.CreateVersion7();
    private static readonly Guid ExpenseType = Guid.CreateVersion7();

    [Fact]
    public void A_new_expense_line_is_open()
    {
        FamilyExpense line = Line();

        Assert.Equal(FamilyExpenseStatus.Open, line.Status);
        Assert.Null(line.StatusDate);
    }

    [Fact]
    public void Complete_sets_status_and_date_once()
    {
        FamilyExpense line = Line();

        Assert.True(line.Complete(Today).IsSuccess);
        Assert.Equal(FamilyExpenseStatus.Completed, line.Status);
        Assert.Equal(Today, line.StatusDate);
        AssertError(line.Complete(Today), CaseDataErrors.ExpenseLineNotOpen);
    }

    [Fact]
    public void Reopen_clears_the_date_and_needs_a_completed_line()
    {
        FamilyExpense line = Line();
        AssertError(line.Reopen(), CaseDataErrors.ExpenseLineNotCompleted);

        Assert.True(line.Complete(Today).IsSuccess);
        Assert.True(line.Reopen().IsSuccess);
        Assert.Equal(FamilyExpenseStatus.Open, line.Status);
        Assert.Null(line.StatusDate);
    }

    [Fact]
    public void Update_keeps_the_status()
    {
        FamilyExpense line = Line();
        Assert.True(line.Complete(Today).IsSuccess);

        Assert.True(line.Update(null, Guid.CreateVersion7(), 75m, "ملاحظة").IsSuccess);
        Assert.Equal(FamilyExpenseStatus.Completed, line.Status);
        Assert.Equal(75m, line.Amount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CreateFromExpense_sets_the_source(bool completes)
    {
        var lineId = Guid.CreateVersion7();
        Result<Need> created = Need.CreateFromExpense(Creation(), lineId, completes);

        Assert.True(created.IsSuccess, created.Error.Code);
        Assert.Equal(lineId, created.Value!.SourceExpenseLineId);
        Assert.Equal(completes, created.Value.CompletesSourceExpense);
        Assert.Equal(NeedStatus.Draft, created.Value.Status);
    }

    [Fact]
    public void CreateFromExpense_refuses_an_empty_line_id() =>
        Assert.True(Need.CreateFromExpense(Creation(), Guid.Empty, false).IsFailure);

    [Fact]
    public void A_plain_need_has_no_source()
    {
        Need need = NeedTests.Created(NeedTests.Finance(100m));

        Assert.Null(need.SourceExpenseLineId);
        Assert.False(need.CompletesSourceExpense);
    }

    [Fact]
    public void DetachSourceExpense_clears_both_fields_and_is_idempotent()
    {
        Need need = Need.CreateFromExpense(Creation(), Guid.CreateVersion7(), true).Value!;

        need.DetachSourceExpense();
        need.DetachSourceExpense();

        Assert.Null(need.SourceExpenseLineId);
        Assert.False(need.CompletesSourceExpense);
    }

    private static FamilyExpense Line()
    {
        Result<FamilyExpense> line = FamilyExpense.Create(Family, null, ExpenseType, 50m, null);
        Assert.True(line.IsSuccess, line.Error.Code);
        return line.Value!;
    }

    private static NeedCreation Creation() =>
        new("NED-2026-000002", Family, Guid.CreateVersion7(), NeedTests.Finance(50m), Today);

    private static void AssertError(Result result, Error expected)
    {
        Assert.True(result.IsFailure);
        Assert.Equal(expected.Code, result.Error.Code);
    }
}
