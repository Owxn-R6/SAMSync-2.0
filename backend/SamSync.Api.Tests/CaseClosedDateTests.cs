using SamSync.Api.Data;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

public sealed class CaseClosedDateTests
{
    [Theory]
    [InlineData("Closed", true, true, "2026-03-05")]
    [InlineData("Resolved", true, false, "2026-03-01")]
    [InlineData("Open", true, true, null)]
    [InlineData("Closed", false, false, null)]
    public void Closed_date_is_sent_only_for_finished_cases(string state, bool resolved, bool closed, string? expected)
    {
        var c = new SharedCase
        {
            State = state,
            ResolvedAt = resolved ? new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero) : null,
            ClosedAt = closed ? new DateTimeOffset(2026, 3, 5, 12, 0, 0, TimeSpan.Zero) : null,
        };

        Assert.Equal(expected, PostgresSamSyncRepository.ClosedOn(c));
    }
}
