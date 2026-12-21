using Beneficiaries.Domain.Needs;

namespace Beneficiaries.Domain.Tests;

/// <summary>F4: a deleted sensitive need keeps its rows hidden through this id.</summary>
public sealed class LegacySensitiveIdTests
{
    [Fact]
    public void Of_keeps_the_id()
    {
        var id = Guid.CreateVersion7();
        Assert.Equal(id, LegacySensitiveId.Of(id).Id);
    }
}
