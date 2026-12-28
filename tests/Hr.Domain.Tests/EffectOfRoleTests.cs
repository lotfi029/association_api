using BuildingBlocks.Access;
using Hr.Domain.Access;

namespace Hr.Domain.Tests;

/// <summary>association_docs#179: what one role changes for one person, beside their other roles and their exceptions.
/// Edit implies View; Approve implies Edit.</summary>
public sealed class EffectOfRoleTests
{
    private const string View = "T.Things.View";
    private const string Edit = "T.Things.Edit";
    private const string Approve = "T.Things.Approve";
    private const string Other = "T.Others.View";

    [Fact]
    public void Implied_permissions_count() =>
        Assert.Equal([Approve, Edit, View], Effect(others: [], role: [Approve]));

    [Fact]
    public void What_another_role_gives_does_not_count() =>
        Assert.Equal([Edit], Effect(others: [View], role: [Edit]));

    [Fact]
    public void What_another_role_gives_by_implication_does_not_count() =>
        Assert.Equal([Other], Effect(others: [Edit], role: [View, Other]));

    [Fact]
    public void An_exception_that_gives_it_already_leaves_nothing() =>
        Assert.Empty(Effect(others: [], role: [Edit], (Edit, true)));

    [Fact]
    public void A_denial_takes_out_what_needs_the_denied_permission() =>
        Assert.Equal([Other], Effect(others: [], role: [Approve, Other], (View, false)));

    [Fact]
    public void A_denial_leaves_what_the_denied_permission_implied() =>
        Assert.Equal([View], Effect(others: [], role: [Edit, View], (Edit, false)));

    [Fact]
    public void A_role_without_permissions_changes_nothing() =>
        Assert.Empty(Effect(others: [View], role: []));

    private static string[] Effect(string[] others, string[] role, params (string Permission, bool IsGranted)[] exceptions) =>
        [.. PermissionEvaluator
            .EffectOfRole(
                others, role, [.. exceptions.Select(e => (e.Permission, e.IsGranted, (DateTimeOffset?)null))],
                new PermissionRegistry([new Source()]))
            .Order(StringComparer.Ordinal)];

    private sealed class Source : IPermissionSource
    {
        public int ExpectedCount => 4;

        public IReadOnlyList<PermissionDefinition> Declare() =>
        [
            new(View, "T", "Things", "View", "عرض"),
            new(Edit, "T", "Things", "Edit", "تعديل", ImpliedBy: View),
            new(Approve, "T", "Things", "Approve", "اعتماد", ImpliedBy: Edit),
            new(Other, "T", "Others", "View", "عرض غيرها"),
        ];
    }
}
