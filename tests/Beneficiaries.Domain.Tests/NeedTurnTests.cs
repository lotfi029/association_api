using Beneficiaries.Domain.Needs;

namespace Beneficiaries.Domain.Tests;

/// <summary>Whose turn a need is on the work list, and whom it waits for.</summary>
public sealed class NeedTurnTests
{
    private static readonly NeedCaller Nobody = new(false, false, false, false, false, false, false);
    private static readonly NeedCaller Everything = new(true, true, true, true, true, true, true);
    private static readonly NeedSupplyState Free = new(true, false);
    private static readonly NeedSupplyState Short = new(false, false);
    private static readonly NeedSupplyState Waiting = new(true, true);

    [Fact]
    public void A_stocked_issue_is_now_for_who_issues_and_waits_for_the_store_for_others()
    {
        Need need = NeedTests.Created(NeedTests.Issue());

        Assert.Equal((NeedTurn.Now, null), NeedTurns.Of(need, Free, Nobody with { Issues = true }));
        Assert.Equal((NeedTurn.Other, NeedWaitsFor.Stock), NeedTurns.Of(need, Free, Everything with { Issues = false }));
    }

    [Fact]
    public void A_stocked_lending_is_now_only_for_who_lends()
    {
        Need need = NeedTests.Created(NeedTests.Lending(receiver: new NeedReceiver("رب الأسرة", null, null)));

        Assert.Equal((NeedTurn.Now, null), NeedTurns.Of(need, Free, Nobody with { Lends = true }));
        Assert.Equal((NeedTurn.Other, NeedWaitsFor.Stock), NeedTurns.Of(need, Free, Everything with { Lends = false }));
    }

    [Fact]
    public void A_short_need_is_a_step_for_who_buys()
    {
        Need need = NeedTests.Created(NeedTests.Issue());

        Assert.Equal((NeedTurn.Step, null), NeedTurns.Of(need, Short, Nobody with { Buys = true }));
        Assert.Equal((NeedTurn.Other, NeedWaitsFor.Stock), NeedTurns.Of(need, Short, Everything with { Buys = false }));
    }

    [Fact]
    public void A_money_need_without_an_account_is_finances_to_execute()
    {
        Need need = NeedTests.Created(NeedTests.Finance(100m, withAccount: false));

        Assert.Equal((NeedTurn.Now, null), NeedTurns.Of(need, Short, Nobody with { Spends = true }));
        Assert.Equal((NeedTurn.Other, NeedWaitsFor.Finance), NeedTurns.Of(need, Short, Everything with { Spends = false }));
    }

    [Fact]
    public void A_waiting_document_is_a_step_for_who_finishes_it()
    {
        Need issue = NeedTests.Created(NeedTests.Issue());
        Need money = NeedTests.Created(NeedTests.Finance(100m));

        Assert.Equal((NeedTurn.Step, null), NeedTurns.Of(issue, Waiting, Nobody with { FinishesIssues = true }));
        Assert.Equal((NeedTurn.Other, NeedWaitsFor.Stock), NeedTurns.Of(issue, Waiting, Everything with { FinishesIssues = false }));
        Assert.Equal((NeedTurn.Step, null), NeedTurns.Of(money, Waiting, Nobody with { FinishesExpenses = true }));
        Assert.Equal((NeedTurn.Other, NeedWaitsFor.Finance), NeedTurns.Of(money, Waiting, Everything with { FinishesExpenses = false }));
    }

    [Fact]
    public void A_lending_without_a_receiver_waits_for_who_registers()
    {
        Need need = NeedTests.Created(NeedTests.Lending(receiver: new NeedReceiver(" ", null, null)));

        Assert.Equal((NeedTurn.Step, null), NeedTurns.Of(need, Free, Nobody with { Updates = true }));
        Assert.Equal((NeedTurn.Other, NeedWaitsFor.Data), NeedTurns.Of(need, Free, Everything with { Updates = false }));
    }

    [Fact]
    public void A_cancelled_need_is_done_for_everyone()
    {
        Need need = NeedTests.Created(NeedTests.Issue());
        Assert.True(need.Cancel("لم يعد مطلوبًا", new DateOnly(2026, 12, 20)).IsSuccess);

        Assert.Equal((NeedTurn.Done, null), NeedTurns.Of(need, Free, Nobody));
    }
}
