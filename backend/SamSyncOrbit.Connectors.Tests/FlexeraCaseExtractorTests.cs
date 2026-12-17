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

    /// <summary>The real shape of Flexera's case table (MyCaseFilter_Apex.getFilteredData_Apex), scrubbed: untagged flat records.</summary>
    internal const string ApexCaseTable = """
        {"actions":[{"id":"403;a","state":"SUCCESS","returnValue":[
          {"Id":"500AA00000ABCDEFGH","Status":"Waiting On","ContactId":"003AA00000ABCDEFGH","OwnerId":"005AA00000ABCDEFGH",
           "Last_Activity_Date__c":"2026-12-15T10:00:00.000Z","CaseNumber":"05100002","End_User_Company__c":"Example Ltd",
           "Origin":"Web","Description":"Agent stops reporting after upgrade","ProductId":"01tAA00000ABCDEFGH",
           "Product_Group__c":"Snow","Product_Name__c":"Snow Inventory Agent","Waiting_On__c":"Customer",
           "CreatedDate":"2026-12-01T09:00:00.000Z","Submitted_By__c":"A Person","Subject":"Agent not reporting",
           "Status_for_Portal__c":"Waiting On Customer","LastModifiedDate":"2026-12-15T10:30:00.000Z","Priority":"High",
           "Case_Origin_Method__c":"Portal","IsEscalated":false,
           "Contact":{"Name":"A Person","Id":"003AA00000ABCDEFGH"},
           "Owner":{"Name":"Support Engineer","Id":"005AA00000ABCDEFGH","CommunityNickname":"eng"},
           "Product":{"Name":"Snow Inventory","Id":"01tAA00000ABCDEFGH"}},
          {"Id":"500AA00000ABCDEFGJ","Status":"Working","CaseNumber":"05100001","Subject":"Licence import fails",
           "Status_for_Portal__c":"Waiting On Engineering","Priority":"Medium","CreatedDate":"2026-11-20T09:00:00.000Z",
           "LastModifiedDate":"2026-12-10T09:00:00.000Z","Product_Name__c":"Snow License Manager"}
        ]}]}
        """;

    [Fact]
    public void Extract_ReadsFlexerasUntaggedApexCaseTable()
    {
        var (cases, saw) = FlexeraCaseExtractor.Extract([ApexCaseTable]);

        Assert.True(saw);
        Assert.Equal(["05100001", "05100002"], cases.Select(c => c.CaseNumber));
        var c = cases.Single(x => x.CaseNumber == "05100002");
        Assert.Equal("500AA00000ABCDEFGH", c.RecordId);
        Assert.Equal("Waiting On Customer", c.Status);
        Assert.Equal("High", c.Priority);
        Assert.Equal("Snow Inventory Agent", c.Product);
        Assert.Equal("Example Ltd", c.AccountName);
        Assert.Equal("A Person", c.ContactName);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 10, 30, 0, TimeSpan.Zero), c.LastModifiedDate);
        Assert.Equal("Waiting On", c.Fields["Status"]);
    }

    [Fact]
    public void UntaggedRecords_NeedACaseIdAndANumber()
    {
        Assert.True(FlexeraCaseExtractor.IsCaseId("500AA00000ABCDE"));
        Assert.True(FlexeraCaseExtractor.IsCaseId("500AA00000ABCDEFGH"));
        Assert.False(FlexeraCaseExtractor.IsCaseId("003AA00000ABCDEFGH")); // a Contact
        Assert.False(FlexeraCaseExtractor.IsCaseId("500"));
        Assert.False(FlexeraCaseExtractor.IsCaseId("500AA00000ABCD<GH"));

        // An account or contact with a number-like field is not a case.
        var (cases, saw) = FlexeraCaseExtractor.Extract(["""{"returnValue":[{"Id":"003AA00000ABCDEFGH","CaseNumber":"1"},{"Id":"500AA00000ABCDEFGH"}]}"""]);
        Assert.False(saw);
        Assert.Empty(cases);
    }
}
