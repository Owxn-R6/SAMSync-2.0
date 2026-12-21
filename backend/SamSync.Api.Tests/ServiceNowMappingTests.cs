using Microsoft.EntityFrameworkCore;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>ServiceNow never creates customers: a user maps each ServiceNow account, or creates a customer from it.</summary>
public sealed class ServiceNowMappingTests
{
    private const string Actor = "lead@example.test";

    [Fact]
    public async Task Mapping_creates_a_customer_from_the_ServiceNow_account_and_makes_the_sync_due()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"sn-mapping-{Guid.NewGuid():N}")
            .Options;
        await using var db = new PlatformDbContext(options);
        db.Users.Add(new SharedUser { Id = Guid.NewGuid(), FullName = "Samira Patel", Email = Actor });
        var sn = new SharedPlatformConnection { Id = Guid.NewGuid(), PlatformType = "ServiceNow", ConnectionName = "SN", AuthMode = "OAuthClientCredentials" };
        db.PlatformConnections.Add(sn);
        db.ConnectionDatasets.Add(new SharedConnectionDataset { Id = Guid.NewGuid(), ConnectionId = sn.Id, DatasetKey = "cases", LastPolledAt = DateTimeOffset.UtcNow });
        var pendingId = Guid.NewGuid();
        db.AccountIdentifiers.Add(new SharedAccountIdentifier
        {
            Id = pendingId, IdentifierType = "servicenow_account_id", IdentifierValue = "sn-acct-1", ExternalName = "Jaguar Land Rover", MappingStatus = "Pending"
        });
        await db.SaveChangesAsync();
        var repo = new PostgresSamSyncRepository(db, new StubMessageBus(), new NoOpOutboundSyncDispatcher());

        var result = (await repo.UpdateMappingAsync(pendingId.ToString(), new ServiceNowAccountMapping { CreateAccount = true }, Actor))!;

        var account = await db.Accounts.AsNoTracking().SingleAsync();
        Assert.Equal(("Jaguar Land Rover", "sn-acct-1", true), (account.Name, account.ServicenowAccountId, account.IsActive));
        Assert.Equal(("Mapped", account.Id.ToString(), "Jaguar Land Rover"), (result.Status, result.MappedAccountId, result.MappedAccountName));
        Assert.Equal(account.Id, (await db.AccountIdentifiers.AsNoTracking().SingleAsync()).AccountId);
        Assert.Null((await db.ConnectionDatasets.AsNoTracking().SingleAsync()).LastPolledAt);
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == "AccountCreatedFromMapping"));

        // Asking again once it's mapped never makes a second customer
        await repo.UpdateMappingAsync(pendingId.ToString(), new ServiceNowAccountMapping { CreateAccount = true, MappedAccountId = account.Id.ToString() }, Actor);
        Assert.Single(await db.Accounts.AsNoTracking().ToListAsync());
    }

    private sealed class StubMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
