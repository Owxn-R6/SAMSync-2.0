using Microsoft.EntityFrameworkCore;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// "Is Vendor Case": a case raised with a vendor (e.g. Flexera) has no ServiceNow ID or "Updated On SN"
/// and is never pushed to ServiceNow. Other cases get both from the ServiceNow sync.
/// </summary>
public sealed class VendorCaseTests
{
    private const string Actor = "sam.taylor@example.com";

    [Fact]
    public async Task Vendor_cases_have_no_servicenow_fields_and_are_never_pushed_to_servicenow()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"vendor-cases-{Guid.NewGuid():N}")
            .Options;
        await using var db = new PlatformDbContext(options);

        // A ServiceNow connection that writes cases back, so any non-vendor save is queued for ServiceNow.
        var snId = Guid.NewGuid();
        db.PlatformConnections.Add(new SharedPlatformConnection
        {
            Id = snId, PlatformType = "ServiceNow", ConnectionName = "SN", BaseUrl = "https://sn.example.com", IsEnabled = true
        });
        db.ConnectionDatasets.Add(new SharedConnectionDataset
        {
            Id = Guid.NewGuid(), ConnectionId = snId, DatasetKey = "cases", DisplayName = "Cases",
            Direction = "Bidirectional", IsEnabled = true, TargetSchema = "shared", TargetTable = "cases"
        });

        var flexera = new SharedCase
        {
            Id = Guid.NewGuid(), CaseSource = "Flexera", VendorName = "Flexera", VendorCaseRef = "05067524",
            CaseNumber = "05067524", IsVendorCase = true, State = "Waiting On Customer", Priority = "Medium"
        };
        var accountId = Guid.NewGuid();
        var fromSn = new SharedCase
        {
            Id = Guid.NewGuid(), AccountId = accountId, CaseSource = "ServiceNow", CaseNumber = "CS0001", ServicenowCaseId = "sn-sys-1",
            ServicenowUpdatedAt = new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero), State = "Open", Priority = "P3"
        };
        db.Cases.AddRange(flexera, fromSn);
        await db.SaveChangesAsync();

        var outbound = new RecordingDispatcher();
        var repo = new PostgresSamSyncRepository(db, new StubMessageBus(), outbound);

        var cases = await repo.GetCasesAsync();
        var vendorDto = cases.Single(c => c.Id == flexera.Id.ToString());
        var snDto = cases.Single(c => c.Id == fromSn.Id.ToString());
        Assert.True(vendorDto.IsVendorCase);
        Assert.Equal("Flexera", vendorDto.CaseSource);
        Assert.Equal(string.Empty, vendorDto.ServiceNowId);
        Assert.Equal(string.Empty, vendorDto.UpdatedOnSn);
        Assert.False(snDto.IsVendorCase);
        Assert.Equal("sn-sys-1", snDto.ServiceNowId);
        Assert.Equal("2026-12-14 12:00", snDto.UpdatedOnSn);
        // The account page's Cases tab matches on accountId
        Assert.Equal(accountId.ToString(), snDto.AccountId);
        Assert.Equal(string.Empty, vendorDto.AccountId);

        // Saving a Flexera case: it stays a vendor case even if the page unticks it, ignores a ServiceNow ID,
        // and nothing is queued for ServiceNow.
        vendorDto.IsVendorCase = false;
        vendorDto.ServiceNowId = "typed-by-hand";
        vendorDto.ShortDescription = "Edited in SAMSync";
        var savedVendor = await repo.UpdateCaseAsync(vendorDto.Id, vendorDto, Actor);
        Assert.True(savedVendor!.IsVendorCase);
        Assert.Equal(string.Empty, savedVendor.ServiceNowId);
        Assert.Empty(outbound.Requests);

        // Ticking a ServiceNow-less internal case as a vendor case keeps it out of ServiceNow too.
        var internalCase = await repo.CreateCaseAsync(new SupportCase
        {
            CaseNumber = "CS-VENDOR-1", ShortDescription = "Raised with a vendor by email", IsVendorCase = true, ServiceNowId = "ignored"
        }, Actor);
        Assert.True(internalCase.IsVendorCase);
        Assert.Equal(string.Empty, internalCase.ServiceNowId);
        Assert.Empty(outbound.Requests);

        // A ServiceNow case still goes back to ServiceNow when saved.
        snDto.ShortDescription = "Edited ServiceNow case";
        var savedSn = await repo.UpdateCaseAsync(snDto.Id, snDto, Actor);
        Assert.False(savedSn!.IsVendorCase);
        Assert.Equal("sn-sys-1", savedSn.ServiceNowId);
        Assert.Single(outbound.Requests);

        db.ChangeTracker.Clear();
        var stored = await db.Cases.AsNoTracking().SingleAsync(c => c.Id == flexera.Id);
        Assert.True(stored.IsVendorCase);
        Assert.Null(stored.ServicenowCaseId);
    }

    private sealed class RecordingDispatcher : IOutboundSyncDispatcher
    {
        public List<OutboundSyncJobRequest> Requests { get; } = [];

        public Task<Guid> EnqueueAsync(OutboundSyncJobRequest request, CancellationToken ct = default)
        {
            Requests.Add(request);
            return Task.FromResult(Guid.NewGuid());
        }
    }

    private sealed class StubMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
