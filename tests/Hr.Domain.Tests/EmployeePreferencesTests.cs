using Hr.Domain.Errors;
using Hr.Domain.Preferences;
using SharedKernel;

namespace Hr.Domain.Tests;

/// <summary>OP-71: the three pin lists of one employee.</summary>
public sealed class EmployeePreferencesTests
{
    [Fact]
    public void New_preferences_are_three_empty_lists()
    {
        EmployeePreferences p = New();

        Assert.Empty(p.MenuPins);
        Assert.Empty(p.CreatePins);
        Assert.Empty(p.ReportPins);
    }

    [Fact]
    public void Preferences_need_an_employee() =>
        AssertError(EmployeePreferences.Create(Guid.Empty), DomainErrors.IdRequired);

    [Fact]
    public void Each_key_replaces_its_own_list_only()
    {
        EmployeePreferences p = New();

        Assert.True(p.Replace("menuPins", ["m1", "m2"]).IsSuccess);
        Assert.True(p.Replace("createPins", ["c1"]).IsSuccess);
        Assert.True(p.Replace("reportPins", ["r1"]).IsSuccess);
        Assert.True(p.Replace("menuPins", ["m3"]).IsSuccess);

        Assert.Equal(["m3"], p.MenuPins);
        Assert.Equal(["c1"], p.CreatePins);
        Assert.Equal(["r1"], p.ReportPins);
    }

    [Fact]
    public void Order_is_kept_and_a_repeated_id_stays_at_its_first_place()
    {
        EmployeePreferences p = New();

        Assert.True(p.Replace("menuPins", ["b", "a", "b", "A", "c", "a"]).IsSuccess);

        Assert.Equal(["b", "a", "A", "c"], p.MenuPins);
    }

    [Fact]
    public void An_empty_list_clears_the_pins()
    {
        EmployeePreferences p = New();
        Assert.True(p.Replace("menuPins", ["a"]).IsSuccess);

        Assert.True(p.Replace("menuPins", []).IsSuccess);

        Assert.Empty(p.MenuPins);
    }

    [Theory]
    [InlineData("other")]
    [InlineData("MenuPins")]
    [InlineData("")]
    [InlineData(null)]
    public void An_unknown_key_is_refused(string? key) =>
        AssertError(New().Replace(key, ["a"]), PreferenceErrors.UnknownKey);

    [Fact]
    public void Fifty_ids_fit_and_fifty_one_do_not()
    {
        EmployeePreferences p = New();
        string[] fifty = [.. Enumerable.Range(1, 50).Select(i => $"id{i}")];

        Assert.True(p.Replace("reportPins", fifty).IsSuccess);
        AssertError(p.Replace("reportPins", [.. fifty, "id51"]), PreferenceErrors.TooManyIds);

        Assert.Equal(fifty, p.ReportPins);
    }

    [Fact]
    public void An_id_of_64_characters_fits_and_65_does_not()
    {
        EmployeePreferences p = New();

        Assert.True(p.Replace("menuPins", [new string('x', 64)]).IsSuccess);
        AssertError(p.Replace("menuPins", [new string('x', 65)]), PreferenceErrors.InvalidId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("a\0b")]
    public void A_bad_id_refuses_the_whole_list_and_changes_nothing(string? id)
    {
        EmployeePreferences p = New();
        Assert.True(p.Replace("menuPins", ["kept"]).IsSuccess);

        AssertError(p.Replace("menuPins", ["good", id]), PreferenceErrors.InvalidId);

        Assert.Equal(["kept"], p.MenuPins);
    }

    [Fact]
    public void A_missing_list_is_refused() =>
        AssertError(New().Replace("menuPins", null), DomainErrors.ValueRequired);

    private static EmployeePreferences New() => EmployeePreferences.Create(Guid.CreateVersion7()).Value!;

    private static void AssertError(Result result, Error expected)
    {
        Assert.True(result.IsFailure);
        Assert.Equal(expected.Code, result.Error.Code);
    }
}
