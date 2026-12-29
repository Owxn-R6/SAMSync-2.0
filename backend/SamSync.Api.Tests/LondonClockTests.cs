using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #662: between midnight and 01:00 in summer the London day is a day ahead of the UTC one.</summary>
public sealed class LondonClockTests
{
    private sealed class At(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static readonly DateTimeOffset Summer = new(2026, 6, 15, 23, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Winter = new(2026, 12, 15, 23, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Today_is_the_London_day()
    {
        Assert.Equal(new DateOnly(2026, 6, 16), LondonClock.Today(new At(Summer)));
        Assert.Equal(new DateOnly(2026, 12, 15), LondonClock.Today(new At(Winter)));
        Assert.Equal(new DateTimeOffset(2026, 6, 15, 23, 0, 0, TimeSpan.Zero), LondonClock.StartOfDay(Summer));
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero), LondonClock.StartOfDay(Winter));
    }

    [Theory]
    [InlineData(6, false)]   // already the 16th in London: the renewal that ended on the 15th is past
    [InlineData(12, true)]   // still the 15th: it ends today
    public void A_renewal_is_past_from_London_midnight(int month, bool stillDue)
    {
        var renewal = new AccountRenewal { AccountId = "a1", EndDate = $"2026-{month:00}-15", Outcome = "Open" };
        var health = AccountHealthRules.ComputeOne(new Account { Id = "a1", Name = "Contoso" }, [], [renewal], [], [], null,
            new HealthScoreSettings(), month == 6 ? Summer : Winter, null);
        Assert.Equal(stillDue, health.Signals.Single(s => s.Key == "renewalNoNotice").Fired);
    }
}
