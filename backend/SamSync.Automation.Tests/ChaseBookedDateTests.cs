using SamSync.Automation;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

public sealed class ChaseBookedDateTests
{
    [Fact]
    public void A_project_booked_for_today_in_London_is_chased_at_0030_BST()
    {
        var project = new SamConsultancyProject { StatusCode = "New", BookedAt = new DateTimeOffset(2026, 6, 16, 0, 0, 0, TimeSpan.Zero) };
        Assert.Single(RuleRecords.Chase([project], true, new DateTimeOffset(2026, 6, 15, 23, 30, 0, TimeSpan.Zero)).Overdue);
        Assert.Empty(RuleRecords.Chase([project], true, new DateTimeOffset(2026, 6, 15, 22, 30, 0, TimeSpan.Zero)).Overdue);
    }
}
