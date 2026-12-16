using SamSyncOrbit.Connectors.Adapters;
using Xunit;

namespace SamSyncOrbit.Connectors.Tests;

public sealed class FlexeraCaseExtractorTests
{
    [Fact]
    public void Extract_ReadsUiApiRecords_BehindTheAuraPrefix()
    {
        const string body = """
            while(1);
            {"actions":[{"returnValue":{"records":[{"apiName":"Case","id":"500X","fields":{
              "CaseNumber":{"value":"02912345"},
              "Subject":{"value":"Inventory agent crash"},
              "Status":{"value":"Awaiting Customer","displayValue":"Awaiting Customer"},
              "Priority":{"value":"2","displayValue":"P2 - High"},
              "CreatedDate":{"value":"2026-12-01T09:00:00.000Z"},
              "LastModifiedDate":{"value":"2026-12-15T10:30:00.000Z"},
              "IsClosed":{"value":false},
              "Account":{"value":{"apiName":"Account","fields":{"Name":{"value":"Example Ltd"}}}}}}]}}]}
            """;

        var (cases, saw) = FlexeraCaseExtractor.Extract([body]);

        Assert.True(saw);
        var c = Assert.Single(cases);
        Assert.Equal("02912345", c.CaseNumber);
        Assert.Equal("500X", c.RecordId);
        Assert.Equal("Inventory agent crash", c.Subject);
        Assert.Equal("Awaiting Customer", c.Status);
        Assert.Equal("P2 - High", c.Priority);
        Assert.Equal("Example Ltd", c.AccountName);
        Assert.False(c.IsClosed);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 10, 30, 0, TimeSpan.Zero), c.LastModifiedDate);
        Assert.Equal("2", c.Fields["Priority"]);
    }

    [Fact]
    public void Extract_ReadsFlatRecords_AndKeepsTheNewestCopyOfEachCase()
    {
        const string older = """{"result":[{"attributes":{"type":"Case"},"Id":"1","CaseNumber":"01","Subject":"old","LastModifiedDate":"2026-12-01T00:00:00Z"}]}""";
        const string newer = """{"result":[{"attributes":{"type":"Case"},"Id":"1","CaseNumber":"01","Subject":"new","LastModifiedDate":"2026-12-02T00:00:00Z","Contact":{"Name":"Sam"}}]}""";

        var (cases, _) = FlexeraCaseExtractor.Extract([newer, older]);

        var c = Assert.Single(cases);
        Assert.Equal("new", c.Subject);
        Assert.Equal("Sam", c.ContactName);
    }

    [Fact]
    public void Extract_IgnoresOtherObjectsAndBrokenBodies()
    {
        const string account = """{"records":[{"apiName":"Account","fields":{"CaseNumber":{"value":"nope"}}}]}""";
        var (cases, saw) = FlexeraCaseExtractor.Extract([account, "not json", "", "while(1);", """{"apiName":"Case","fields":{}}"""]);

        Assert.Empty(cases);
        Assert.True(saw); // a Case object without a number still shows the list answered
        Assert.False(FlexeraCaseExtractor.Extract([account]).SawCaseData);
    }

    [Fact]
    public void Extract_SurvivesDeepNesting()
    {
        var deep = string.Concat(Enumerable.Repeat("{\"a\":", 200)) + "1" + new string('}', 200);
        var (cases, saw) = FlexeraCaseExtractor.Extract([deep]);
        Assert.Empty(cases);
        Assert.False(saw);
    }
}
