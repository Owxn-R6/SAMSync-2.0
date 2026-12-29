using SamSync.Api.Data;
using SamSyncOrbit.SharedData;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #673: booked dates and "HOT since" around 23:30 UTC in British Summer Time.</summary>
public sealed class BookedDateTests
{
    private static readonly DateTimeOffset LateSummer = new(2026, 6, 15, 23, 30, 0, TimeSpan.Zero);   // 00:30 on the 16th in London

    [Fact]
    public void A_booked_date_is_the_calendar_date_it_was_typed_as()
    {
        var booked = LondonClock.ParseBooked("2026-06-16");
        Assert.Equal(new DateTimeOffset(2026, 6, 16, 0, 0, 0, TimeSpan.Zero), booked);
        Assert.Equal(new DateOnly(2026, 6, 16), LondonClock.BookedDate(booked!.Value));
        Assert.Equal(LondonClock.Date(LateSummer), LondonClock.BookedDate(booked.Value));   // due today, not tomorrow
        Assert.Null(LondonClock.ParseBooked(""));
    }

    [Fact]
    public void Hot_since_is_the_London_day()
    {
        var shown = HotCustomerRules.SinceValue(LateSummer);
        Assert.StartsWith("2026-06-16T00:00:00", shown);
        Assert.False(HotCustomerRules.SinceChanged(LateSummer, HotCustomerRules.ParseSince(shown)));
        Assert.True(HotCustomerRules.SinceChanged(LateSummer, HotCustomerRules.ParseSince("2026-06-15")));
        Assert.Equal(0, HotCustomerRules.DurationDays(LateSummer, null, LateSummer.AddHours(12)));
        Assert.Equal(1, HotCustomerRules.DurationDays(LateSummer.AddHours(-1), null, LateSummer));
    }
}
