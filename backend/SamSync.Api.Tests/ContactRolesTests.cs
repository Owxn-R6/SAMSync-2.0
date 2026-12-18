using SamSync.Api.Data;
using SamSync.Api.Models;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Each account's Main and Backup contact (Rob, 18 Dec 2026). The same rule as ORBIT's (orbit/tests/Orbit.Tests/SamSyncTests.cs).</summary>
public sealed class ContactRolesTests
{
    static readonly DateTimeOffset Older = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
    static readonly DateTimeOffset Newer = new(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);

    static List<ContactRoles.Person> People() =>
    [
        new("lee", "Lee Lead", true, "sn-lee", Older),
        new("pat", "Pat Primary", false, "sn-pat", Older),
        new("bea", "Bea Recent", false, "sn-bea", Newer),
        new("al", "Al Old", false, null, Older),
    ];

    [Fact]
    public void ServiceNowsPrimaryContact_IsMain_AheadOfTheLead()
    {
        var (main, backup) = ContactRoles.Pick(People(), "sn-pat");
        Assert.Equal("pat", main);
        Assert.Equal("bea", backup);
    }

    [Fact]
    public void WithNoPrimary_OrOneSamSyncDoesntHave_TheLeadIsMain()
    {
        Assert.Equal("lee", ContactRoles.Pick(People(), null).Main);
        Assert.Equal("lee", ContactRoles.Pick(People(), "sn-not-here").Main);
        Assert.Equal("bea", ContactRoles.Pick(People(), null).Backup);
    }

    [Fact]
    public void OneContact_IsMainWithNoBackup_AndNoLeadOrPrimary_MeansNeither()
    {
        Assert.Equal(("solo", (string?)null), ContactRoles.Pick([new("solo", "Solo", false, "sn-solo", Older)], "sn-solo"));
        Assert.Equal(((string?)null, (string?)null), ContactRoles.Pick([new("a", "A", false, null, Older), new("b", "B", false, null, Newer)], null));
    }

    [Fact]
    public void ABlankServiceNowIdNeverMatchesTheprimary()
    {
        Assert.Equal("lee", ContactRoles.Pick([new("lee", "Lee", true, null, Older), new("x", "X", false, "", Newer)], "").Main);
    }

    [Theory]
    [InlineData("{\"primary_contact\":{\"value\":\"abc123\",\"display_value\":\"Somebody\"}}", "abc123")]
    [InlineData("{\"primary_contact\":\"abc123\"}", "abc123")]
    [InlineData("{\"primary_contact\":{\"value\":\"\"}}", null)]
    [InlineData("{\"name\":\"No primary\"}", null)]
    [InlineData("not json", null)]
    [InlineData(null, null)]
    public void ThePrimaryContactIsReadFromServiceNowsAccountRecord(string? payload, string? expected)
    {
        Assert.Equal(expected, ContactRoles.PrimaryFromPayload(payload));
    }

    [Fact]
    public async Task TheInMemoryRepository_MarksMainAndBackup()
    {
        var store = new InMemoryStore();
        store.Contacts.Clear();
        store.Contacts.Add(new AccountContact { Id = "c1", AccountId = "a1", FullName = "Lead Person", IsLeadContact = true });
        store.Contacts.Add(new AccountContact { Id = "c2", AccountId = "a1", FullName = "Other Person" });
        store.Contacts.Add(new AccountContact { Id = "c3", AccountId = "a2", FullName = "Nobody Ticked" });
        var repo = new InMemorySamSyncRepository(store);

        var contacts = await repo.GetContactsAsync();

        Assert.Equal(ContactRoles.Main, contacts.Single(c => c.Id == "c1").ContactRole);
        Assert.Equal(ContactRoles.Backup, contacts.Single(c => c.Id == "c2").ContactRole);
        Assert.Equal(string.Empty, contacts.Single(c => c.Id == "c3").ContactRole);
    }
}
