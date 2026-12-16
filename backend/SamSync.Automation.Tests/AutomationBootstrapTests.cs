using SamSync.Automation;
using Xunit;

namespace SamSync.Automation.Tests;

public class AutomationBootstrapTests
{
    // ExecuteSqlRaw formats the SQL with string.Format, so an undoubled brace threw
    // "Failure to parse near offset 550" on every start and the DDL never ran.
    [Fact]
    public void BootstrapDdl_SurvivesExecuteSqlRawFormatting()
    {
        var sql = string.Format(AutomationBootstrap.DdlSql, Array.Empty<object>());

        Assert.Contains("DEFAULT '{}'::jsonb", sql);
        Assert.DoesNotContain("{{", sql);
    }
}
