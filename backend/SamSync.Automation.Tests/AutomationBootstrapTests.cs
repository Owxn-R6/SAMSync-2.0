using SamSync.Automation;
using Xunit;

namespace SamSync.Automation.Tests;

public class AutomationBootstrapTests
{
    // ExecuteSqlRaw formats the SQL with string.Format. A lone '{}' threw a FormatException once a minute on dev.
    [Fact]
    public void AutomationRulesDdl_survives_string_format_and_keeps_the_jsonb_default()
    {
        var formatted = string.Format(System.Globalization.CultureInfo.InvariantCulture, AutomationBootstrap.AutomationRulesDdl);
        Assert.Contains("DEFAULT '{}'::jsonb", formatted);
        Assert.Contains("CREATE TABLE IF NOT EXISTS platform.automation_rules", formatted);
    }
}
