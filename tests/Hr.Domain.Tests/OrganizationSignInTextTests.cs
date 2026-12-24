using Hr.Domain.Errors;
using Hr.Domain.Organization;
using SharedKernel;

namespace Hr.Domain.Tests;

/// <summary>OP-80: the two lines about the association on the sign-in panel.</summary>
public sealed class OrganizationSignInTextTests
{
    [Fact]
    public void A_new_profile_has_no_lines()
    {
        OrganizationProfile p = New();

        Assert.Null(p.SignInLine1);
        Assert.Null(p.SignInLine2);
    }

    [Fact]
    public void Both_lines_are_saved_trimmed()
    {
        OrganizationProfile p = New();

        Assert.True(p.SetSignInText("  first ", "second").IsSuccess);

        Assert.Equal("first", p.SignInLine1);
        Assert.Equal("second", p.SignInLine2);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_line_becomes_null(string? blank)
    {
        OrganizationProfile p = New();
        Assert.True(p.SetSignInText("first", "second").IsSuccess);

        Assert.True(p.SetSignInText(blank, "second").IsSuccess);

        Assert.Null(p.SignInLine1);
        Assert.Equal("second", p.SignInLine2);
    }

    [Fact]
    public void A_line_of_150_characters_fits()
    {
        OrganizationProfile p = New();
        string longest = new('x', 150);

        Assert.True(p.SetSignInText(longest, $" {longest} ").IsSuccess);

        Assert.Equal(longest, p.SignInLine1);
        Assert.Equal(longest, p.SignInLine2);
    }

    [Fact]
    public void A_line_of_151_characters_is_refused_and_changes_nothing()
    {
        OrganizationProfile p = New();
        Assert.True(p.SetSignInText("first", "second").IsSuccess);

        AssertError(p.SetSignInText(new string('x', 151), "new"), OrganizationErrors.SignInLineTooLong);
        AssertError(p.SetSignInText("new", new string('x', 151)), OrganizationErrors.SignInLineTooLong);

        Assert.Equal("first", p.SignInLine1);
        Assert.Equal("second", p.SignInLine2);
    }

    [Theory]
    [InlineData("a\0b")]
    [InlineData("a\nb")]
    public void A_control_character_is_refused(string line) =>
        AssertError(New().SetSignInText("first", line), DomainErrors.ValueInvalid);

    [Fact]
    public void Saving_the_letterhead_leaves_the_lines_and_saving_the_lines_leaves_the_letterhead()
    {
        OrganizationProfile p = New();
        Assert.True(p.SetSignInText("first", "second").IsSuccess);

        Assert.True(p.Update(Values("another name")).IsSuccess);
        Assert.Equal("first", p.SignInLine1);
        Assert.Equal("second", p.SignInLine2);

        Assert.True(p.SetSignInText(null, null).IsSuccess);
        Assert.Equal("another name", p.NameAr);
        Assert.Equal("2157", p.RegistrationNo);
        Assert.Equal("address", p.Address);
    }

    private static OrganizationProfile New() => OrganizationProfile.Create(Values("name")).Value!;

    private static OrganizationValues Values(string name) => new(name, null, null, null, "2157", "2014", "address", "phone");

    private static void AssertError(Result result, Error expected)
    {
        Assert.True(result.IsFailure);
        Assert.Equal(expected.Code, result.Error.Code);
    }
}
