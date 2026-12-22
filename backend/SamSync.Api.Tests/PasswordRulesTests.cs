using SamSyncOrbit.SharedData.Auth;
using Xunit;

namespace SamSync.Api.Tests;

// The rules shared by SAMSync, the admin console and ORBIT (ORBIT's copy is checked by orbit/tests too)
public class PasswordRulesTests
{
    [Theory]
    [InlineData("Blue-Kettle-42")]
    [InlineData("Correct£Horse9battery")]
    [InlineData("Ünïcode-Pässword1")]
    public void A_strong_password_passes(string password) =>
        Assert.Null(PasswordRules.Problem(password, "Testing Person", "testing@testingrob.com"));

    [Theory]
    [InlineData("Sh0rt!pass", "at least 12 characters")]
    [InlineData("all-lower-case-1", "a capital letter")]
    [InlineData("ALL-UPPER-CASE-1", "a small letter")]
    [InlineData("No-Numbers-Here!", "a number")]
    [InlineData("NoSpecials12345", "a special character")]
    [InlineData("Spaces Dont Count 1", "a special character")]
    public void Each_missing_kind_is_named(string password, string expected)
    {
        var problem = PasswordRules.Problem(password);
        Assert.NotNull(problem);
        Assert.Contains(expected, problem);
    }

    [Fact]
    public void Several_missing_kinds_are_listed_together() =>
        Assert.Equal("Your password needs at least 12 characters, a capital letter, a number and a special character (like ! ? # or £).", PasswordRules.Problem("abc"));

    [Theory]
    [InlineData("Testing-Rocks-99")]          // the part of the email before the @
    [InlineData("My-Robinson-Pass1")]         // a part of their name
    [InlineData("xx-CARTER-2026!!")]          // any capitals
    public void Their_name_or_email_is_refused(string password) =>
        Assert.Equal("Your password can't contain your name or email.", PasswordRules.Problem(password, "Jamie Robinson Carter", "testing@testingrob.com"));

    [Fact]
    public void Short_bits_of_a_name_are_ignored() =>
        Assert.Null(PasswordRules.Problem("Al-Ed-Kettles-7", "Al Ed", "al.ed@softcat.example"));

    [Fact]
    public void A_very_long_password_is_refused() =>
        Assert.Contains("longer than 128", PasswordRules.Problem("Aa1!" + new string('x', 130)));
}
