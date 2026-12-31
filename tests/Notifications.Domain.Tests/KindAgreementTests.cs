using Notifications.Application.Kinds;
using Notifications.Domain;

namespace Notifications.Domain.Tests;

/// <summary>What a kind's records ask of a person, and what its definition offers it by in «ما يصلني» (association_docs#296).</summary>
public class KindAgreementTests
{
    private const string Collect = "Finance.Loans.Collect";
    private const string Submit = "Finance.Transactions.Submit";
    private const string Health = "Inventory.Beneficiaries.Members.Health";

    [Fact]
    public void A_record_that_asks_for_what_its_kind_says_agrees()
    {
        Assert.True(Kind([Collect]).Agrees(new([Collect]) { OnlyEmployeeId = Guid.NewGuid(), FundId = Guid.NewGuid() }));
        Assert.True(Kind([]).Agrees(new([]) { OnlyEmployeeId = Guid.NewGuid() }));
        Assert.True(Kind([Submit], also: [Collect]).Agrees(new([Submit]) { AllOf = [Collect, Health] }));
        Assert.True(Kind([Submit], also: ["Finance.Funds.AllFunds"]).Agrees(new([Submit]) { AllFunds = true }));
    }

    [Fact]
    public void One_that_asks_for_more_or_less_does_not()
    {
        Assert.False(Kind([]).Agrees(new([Collect]) { OnlyEmployeeId = Guid.NewGuid() })); // offered to everyone, told to some
        Assert.False(Kind([Collect]).Agrees(new([Submit])));
        Assert.False(Kind([Collect, Submit]).Agrees(new([Collect])));
        Assert.False(Kind([Submit], also: [Collect]).Agrees(new([Submit])));
        Assert.False(Kind([Submit]).Agrees(new([Submit]) { AllOf = [Collect] }));
        Assert.False(Kind([Submit]).Agrees(new([Submit]) { AllFunds = true }));
    }

    [Fact]
    public void Where_records_differ_each_asks_for_one_of_those_the_kind_says()
    {
        KindDefinition either = Kind([Collect, Submit]) with { RecordsDiffer = true };

        Assert.True(either.Agrees(new([Collect])));
        Assert.True(either.Agrees(new([Submit])));
        Assert.False(either.Agrees(new([Submit, "Kitchen.Purchases.Manage"])));
        Assert.False(either.Agrees(new([]) { OnlyEmployeeId = Guid.NewGuid() }));
        Assert.True((Kind([]) with { RecordsDiffer = true }).Agrees(new([Submit]) { AllFunds = true })); // a draft asks for what its page asks
    }

    private static KindDefinition Kind(string[] receivedBy, string[]? also = null) =>
        new(1, "finance", (int n) => "نص") { ReceivedBy = receivedBy, AlsoNeeds = also ?? [] };
}
