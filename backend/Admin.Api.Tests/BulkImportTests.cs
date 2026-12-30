using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Admin.Api.Auth;
using Admin.Api.Services;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>Issue #403 and #487: the Admin console import. Dry run writes nothing, apply is one audited batch, undo refuses changed records.</summary>
public sealed class BulkImportTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static string _role = "Admin";
    private readonly string _dbName = $"bulk-{Guid.NewGuid():N}";
    private static readonly Guid Contoso = Guid.NewGuid();
    private static readonly Guid Fabrikam = Guid.NewGuid();

    private SamSyncDbContext Db() => new(new DbContextOptionsBuilder<SamSyncDbContext>().UseInMemoryDatabase(_dbName).Options);

    /// <param name="postgres">A real database to use instead of the in-memory one.</param>
    private HttpClient Client(string role = "Admin", string? postgres = null)
    {
        _role = role;
        var name = _dbName;
        return factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=5432;Database=fake_db;Username=fake;Password=fake");
            builder.UseSetting("AUTH_SIGNING_KEY", "test-signing-key-at-least-32-chars-0123456789");
            builder.ConfigureTestServices(services =>
            {
                foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService) || d.ServiceType == typeof(SamSyncDbContext)
                             || (d.ServiceType.IsGenericType && d.ServiceType.GenericTypeArguments.Contains(typeof(SamSyncDbContext)))).ToList())
                    services.Remove(d);
                if (postgres is null) services.AddDbContext<SamSyncDbContext>(o => o.UseInMemoryDatabase(name));
                else services.AddDbContext<SamSyncDbContext>(o => o.UseSharedPostgres(postgres));
                services.AddTransient<RoleAuthHandler>();
                services.PostConfigure<AuthenticationOptions>(o =>
                {
                    if (o.SchemeMap.TryGetValue(AdminSignedCookieAuthHandler.SchemeName, out var scheme)) scheme.HandlerType = typeof(RoleAuthHandler);
                });
            });
        }).Unlocked().CreateBrowserClient();
    }

    private static readonly Guid Casey = Guid.NewGuid();

    private async Task SeedAsync()
    {
        await using var db = Db();
        db.Accounts.AddRange(
            new SharedAccount { Id = Contoso, Name = "Contoso", ServicenowAccountId = "SN-1", AccountManager = "Pat" },
            new SharedAccount { Id = Fabrikam, Name = "Fabrikam" });
        db.Contacts.Add(new SharedContact { Id = Guid.NewGuid(), AccountId = Contoso, FullName = "Alex Doe", Email = "alex@contoso.example", AccountPermission = "User" });
        db.Users.Add(new SharedUser { Id = Casey, FullName = "Casey Jay", Email = "casey.jay@example.com", TeamName = "Customer Journey" });
        await db.SaveChangesAsync();
    }

    private static MultipartFormDataContent Form(string recordType, string fileName, byte[] content, Dictionary<string, string>? mapping = null)
    {
        var form = new MultipartFormDataContent
        {
            { new ByteArrayContent(content), "file", fileName },
            { new StringContent(recordType), "recordType" },
        };
        if (mapping is not null) form.Add(new StringContent(JsonSerializer.Serialize(mapping)), "mapping");
        return form;
    }

    private static MultipartFormDataContent Csv(string recordType, string csv, Dictionary<string, string>? mapping = null)
        => Form(recordType, "data.csv", Encoding.UTF8.GetBytes(csv), mapping);

    // ------------------------------------------------------------ parsing and mapping

    [Fact]
    public void Csv_reads_quotes_commas_and_line_breaks_inside_quotes()
    {
        var sheet = BulkImport.Read(new MemoryStream(Encoding.UTF8.GetBytes("\uFEFFName,Note\r\n\"Smith, Jo\",\"said \"\"hi\"\"\nthen left\"\r\n\r\nPlain,\n")), "x.csv");
        Assert.Equal(["Name", "Note"], sheet.Headers);
        Assert.Equal(2, sheet.Rows.Count);
        Assert.Equal(["Smith, Jo", "said \"hi\"\nthen left"], sheet.Rows[0]);
        Assert.Equal(["Plain", ""], sheet.Rows[1]);
    }

    [Fact]
    public void Xlsx_reads_the_first_sheet_with_shared_and_inline_strings_and_gaps()
    {
        var sheet = BulkImport.Read(new MemoryStream(Xlsx()), "x.xlsx");
        Assert.Equal(["Name", "Hours", "Booked"], sheet.Headers);
        Assert.Equal(["Contoso", "", "45658"], sheet.Rows[0]);
    }

    [Fact]
    public void Unreadable_or_unsupported_files_are_refused()
    {
        Assert.Throws<BulkImport.ImportFileException>(() => BulkImport.Read(new MemoryStream([1, 2, 3]), "x.xlsx"));
        Assert.Throws<BulkImport.ImportFileException>(() => BulkImport.Read(new MemoryStream([1, 2, 3]), "x.xls"));
        Assert.Throws<BulkImport.ImportFileException>(() => BulkImport.Read(new MemoryStream(Encoding.UTF8.GetBytes("A,a\n1,2")), "x.csv"));
    }

    [Fact]
    public void Headers_are_matched_to_fields_by_key_label_or_usual_name()
    {
        var map = BulkImport.AutoMap(BulkImport.FindType("contacts")!, ["Account Name", "Full name", "E-mail", "Job title", "Shoe size"]);
        Assert.Equal(new Dictionary<string, string> { ["Account Name"] = "customer", ["Full name"] = "fullName", ["E-mail"] = "email", ["Job title"] = "jobRole" }, map);
        Assert.Contains("Map a column to", BulkImport.CheckMapping(BulkImport.FindType("contacts")!, ["Full name"], new Dictionary<string, string> { ["Full name"] = "fullName" }));
    }

    // ------------------------------------------------------------ dry run, matching, validation

    [Fact]
    public async Task Dry_run_matches_by_servicenow_id_then_name_and_writes_nothing()
    {
        await SeedAsync();
        var res = await Client().PostAsync("/api/bulk-import/preview",
            Csv("customers", "ServiceNow ID,Name,Account manager\nSN-1,Contoso Ltd,pat\n,Fabrikam,Sam\n,Fabrikam,Pat\nSN-9,Northwind,\n,,Jo\n"));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var rows = (await res.Content.ReadFromJsonAsync<JsonObject>())!["rows"]!.AsArray();
        Assert.Equal(["update", "update", "error", "create", "error"], rows.Select(r => (string)r!["action"]!));
        Assert.Equal("Contoso", (string)rows[0]!["changes"]!["name"]!["from"]!); // renamed, matched by ServiceNow ID
        Assert.Null(rows[0]!["changes"]!["accountManager"]); // "pat" is the saved "Pat"
        Assert.Contains("same record", (string)rows[2]!["errors"]![0]!);
        Assert.Contains("Customer name is required.", rows[4]!["errors"]!.AsArray().Select(e => (string)e!));

        await using var db = Db();
        Assert.Equal("Contoso", (await db.Accounts.SingleAsync(a => a.Id == Contoso)).Name);
        Assert.Equal(2, await db.Accounts.CountAsync());
        Assert.Empty(db.BulkImportBatches);
    }

    [Fact]
    public async Task Rows_are_checked_with_samsyncs_own_contact_rules_and_an_error_blocks_the_whole_apply()
    {
        await SeedAsync();
        var csv = "Customer,Full name,Email,Permission\nContoso,Alex Doe,ALEX@contoso.example,Administrator\nContoso,Bo,bo-at-example,User\nNobody,Cy,,User\nFabrikam,Di,,Owner\n";
        var res = await Client().PostAsync("/api/bulk-import/apply", Csv("contacts", csv));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        var rows = (await res.Content.ReadFromJsonAsync<JsonObject>())!["rows"]!.AsArray();
        Assert.Equal("update", (string)rows[0]!["action"]!); // matched by email, any case
        Assert.Equal("Email must be a valid address.", (string)rows[1]!["errors"]![0]!);
        Assert.Equal("No customer matches Nobody.", (string)rows[2]!["errors"]![0]!);
        Assert.StartsWith("Customer permission must be one of", (string)rows[3]!["errors"]![0]!);

        await using var db = Db();
        Assert.Equal("User", (await db.Contacts.SingleAsync()).AccountPermission);
        Assert.Empty(db.BulkImportBatches);
    }

    [Fact]
    public async Task An_unchanged_saved_permission_imports_and_spelling_variants_are_normalised()
    {
        // Issue #726: ServiceNow sync saves no permission, and older rows may hold one that isn't on the list
        await SeedAsync();
        await using (var seed = Db())
        {
            seed.Contacts.AddRange(
                new SharedContact { Id = Guid.NewGuid(), AccountId = Contoso, FullName = "No Permission" },
                new SharedContact { Id = Guid.NewGuid(), AccountId = Contoso, FullName = "Old Value", AccountPermission = "Owner" });
            await seed.SaveChangesAsync();
        }
        var res = await Client().PostAsync("/api/bulk-import/apply", Csv("contacts",
            "Customer,Full name,Application role,Permission\nContoso,No Permission,Buyer,\nContoso,Old Value,Buyer,Owner\nContoso,Alex Doe,Buyer,viewer  with reports\n"));
        Assert.True(res.IsSuccessStatusCode, await res.Content.ReadAsStringAsync());

        await using var db = Db();
        var saved = await db.Contacts.ToDictionaryAsync(c => c.FullName, c => c.AccountPermission);
        Assert.Null(saved["No Permission"]);
        Assert.Equal("Owner", saved["Old Value"]);
        Assert.Equal("Viewer with reports", saved["Alex Doe"]);
    }

    [Fact]
    public async Task Bad_cell_values_and_renewal_rules_are_reported_per_row()
    {
        await SeedAsync();
        var res = await Client().PostAsync("/api/bulk-import/preview",
            Csv("renewals", "Customer,Start,End,Licences,Outcome\nContoso,2025-01-01,2026-01-01,ten,Open\nContoso,2025-01-01,2024-01-01,5,Maybe\nFabrikam,01/02/2024,45658,5,Renewed\n"));
        var rows = (await res.Content.ReadFromJsonAsync<JsonObject>())!["rows"]!.AsArray();
        Assert.Equal("Licence count must be a whole number.", (string)rows[0]!["errors"]![0]!);
        var second = rows[1]!["errors"]!.AsArray().Select(e => (string)e!).ToList();
        Assert.Contains(second, e => e.StartsWith("Outcome must be one of"));
        Assert.Contains("End date can't be before the start date.", second);
        Assert.Equal("create", (string)rows[2]!["action"]!);
        Assert.Equal("2025-01-01", (string)rows[2]!["changes"]!["endDate"]!["to"]!); // Excel serial 45658
    }

    // Issue #488: a value not on a dropdown list is added to it, with the import and only when it's applied
    [Fact]
    public async Task Unknown_dropdown_values_are_added_to_their_list_when_the_import_is_applied()
    {
        await SeedAsync();
        await using (var db = Db())
        {
            db.LookupCatalog.AddRange(
                new SamLookupItem { Id = Guid.NewGuid(), Category = OptionLists.BillingSchedule, Code = "1", DisplayName = "1 Year", SortOrder = 10 });
            await db.SaveChangesAsync();
        }
        var client = Client();
        const string csv = "ServiceNow ID,Billing schedule\nSN-1,Gold  Tier\n";

        var preview = (await (await client.PostAsync("/api/bulk-import/preview", Csv("customers", csv))).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(["Billing schedule: Gold Tier"], preview["newListValues"]!.AsArray().Select(v => (string)v!));
        Assert.Equal("update", (string)preview["rows"]![0]!["action"]!);
        await using (var db = Db()) Assert.DoesNotContain(db.LookupCatalog, l => l.DisplayName == "Gold Tier");   // a dry run adds nothing

        var applied = await client.PostAsync("/api/bulk-import/apply", Csv("customers", csv));
        Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
        Assert.Single((await applied.Content.ReadFromJsonAsync<JsonObject>())!["newListValues"]!.AsArray());
        await using (var db = Db())
        {
            Assert.Equal(["1 Year", "Gold Tier"], (await OptionLists.OfferedAsync(db))[OptionLists.BillingSchedule]);
            Assert.Equal("Gold Tier", (await db.Accounts.SingleAsync(x => x.Id == Contoso)).BillingSchedule);
        }
    }

    // db/163: managed service follows the SAM Intelligence product, so a file can't set it
    [Fact]
    public async Task A_file_cant_tick_managed_service()
    {
        await SeedAsync();
        var res = await Client().PostAsync("/api/bulk-import/preview", Csv("customers", "ServiceNow ID,Managed service\nSN-1,yes\n"));
        var row = (await res.Content.ReadFromJsonAsync<JsonObject>())!["rows"]![0]!;
        Assert.Equal("error", (string)row["action"]!);
        Assert.Contains("SAM Intelligence product", (string)row["errors"]![0]!);
    }

    // ------------------------------------------------------------ apply and undo

    [Fact]
    public async Task A_new_project_needs_a_cjt_and_hours_from_0_to_1000_and_an_older_one_updates_without()
    {
        await SeedAsync();
        await using (var db = Db())
        {
            db.ConsultancyProjects.Add(new SamConsultancyProject { Id = Guid.NewGuid(), AccountId = Contoso, ProjectName = "Old", EstimatedHours = 10 });
            db.ConsultancyTasks.Add(new SamConsultancyTask { Id = Guid.NewGuid(), TaskName = "Unused" });
            await db.SaveChangesAsync();
        }
        var client = Client();
        async Task<JsonArray> Preview(string type, string csv)
            => (await (await client.PostAsync("/api/bulk-import/preview", Csv(type, csv))).Content.ReadFromJsonAsync<JsonObject>())!["rows"]!.AsArray();

        var rows = await Preview("consultancy", "Customer,Project name,Hours,CJT\nContoso,No CJT,1,\nContoso,Too long,4320,Casey Jay\nContoso,Part hours,22.5,casey.jay@example.com\nContoso,Old,10,\n");
        Assert.Equal(("error", "Pick the CJT who manages this project."), ((string)rows[0]!["action"]!, (string)rows[0]!["errors"]![0]!));
        Assert.Equal("Hours must be from 0 to 1000.", (string)rows[1]!["errors"]![0]!);
        Assert.Equal(("create", "22.5"), ((string)rows[2]!["action"]!, (string)rows[2]!["changes"]!["estimatedHours"]!["to"]!));
        Assert.Equal("skip", (string)rows[3]!["action"]!);

        rows = await Preview("consultancy", "Customer,Project name,Project owner\nContoso,Old,Casey Jay\n");
        Assert.Equal(("update", "Casey Jay"), ((string)rows[0]!["action"]!, (string)rows[0]!["changes"]!["cjt"]!["to"]!));

        rows = await Preview("tasks", "Customer,Project name,Task name,Hours\nContoso,Old,Long,4320\n");
        Assert.Equal("Hours must be from 0 to 1000.", (string)rows[0]!["errors"]![0]!);
    }

    [Fact]
    public async Task Time_taken_imports_as_history_is_audited_and_undone_and_a_fixed_plan_stays()
    {
        await SeedAsync();
        var (project, task, sow) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await using (var db = Db())
        {
            db.ConsultancyProjects.Add(new SamConsultancyProject { Id = project, AccountId = Contoso, ProjectName = "Old", SowLockedAt = DateTimeOffset.UtcNow });
            db.ConsultancyTasks.Add(new SamConsultancyTask { Id = task, ProjectId = project, TaskName = "Kick off", EstimatedHours = 2 });
            db.ConsultancyTasks.Add(new SamConsultancyTask { Id = sow, ProjectId = project, TaskName = "Set up", EstimatedHours = 4, SowKey = "platform:x" });
            await db.SaveChangesAsync();
        }
        var client = Client();
        const string head = "Customer,Project name,Task name,Status,Hours,Time taken\n";
        var rows = (await (await client.PostAsync("/api/bulk-import/preview", Csv("tasks", head + "Contoso,Old,Set up,New,8,\nContoso,Old,Kick off,New,2,1001\n"))).Content.ReadFromJsonAsync<JsonObject>())!["rows"]!.AsArray();
        Assert.Equal(ProjectTime.PlanIsFixed, (string)rows[0]!["errors"]![0]!);
        Assert.Equal(ProjectTime.TakenRange, (string)rows[1]!["errors"]![0]!);

        // Completed with nothing entered is history, so it's allowed
        var res = await client.PostAsync("/api/bulk-import/apply", Csv("tasks", head + "Contoso,Old,Set up,Completed,4,\nContoso,Old,Kick off,Completed,2,3.5\n"));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var batch = (Guid)(await res.Content.ReadFromJsonAsync<JsonObject>())!["batchId"]!;
        await using (var db = Db())
        {
            Assert.Equal(3.5m, (await db.ConsultancyTasks.SingleAsync(t => t.Id == task)).ActualHours);
            Assert.Contains("3.5", (await db.AuditLogs.SingleAsync(a => a.Action == "TaskUpdated" && a.EntityId == task)).DiffJson);
        }
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/bulk-import/batches/{batch}/undo", null)).StatusCode);
        await using (var db = Db()) Assert.Null((await db.ConsultancyTasks.SingleAsync(t => t.Id == task)).ActualHours);
    }

    [Fact]
    public async Task Apply_writes_one_audited_batch_and_undo_puts_everything_back()
    {
        await SeedAsync();
        var client = Client();
        var res = await client.PostAsync("/api/bulk-import/apply",
            Csv("consultancy", "Customer,Project name,Hours,Chargeable,Revenue\nContoso,Healthcheck 2025,10,yes,\"1,500.50\"\nSN-1,X,1,no,0\n",
                new() { ["Customer"] = "customer", ["Project name"] = "projectName", ["Hours"] = "estimatedHours", ["Chargeable"] = "chargeable", ["Revenue"] = "revenue" }));
        // "SN-1" is not a customer name
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);

        res = await client.PostAsync("/api/bulk-import/apply", Csv("consultancy", "Customer,Project name,Hours,Chargeable,Revenue,CJT\nContoso,Healthcheck 2025,10,yes,\"1,500.50\",Casey Jay\n"));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var batchId = (Guid)(await res.Content.ReadFromJsonAsync<JsonObject>())!["batchId"]!;

        // The same file again changes one field of the project it created
        res = await client.PostAsync("/api/bulk-import/apply", Csv("consultancy", "Customer,Project name,Hours\nContoso,Healthcheck 2025,12\n"));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var secondId = (Guid)(await res.Content.ReadFromJsonAsync<JsonObject>())!["batchId"]!;

        await using (var db = Db())
        {
            var project = await db.ConsultancyProjects.SingleAsync();
            Assert.Equal((12, 1500.50m, true, Contoso), (project.EstimatedHours, project.Revenue, project.IsChargeable, project.AccountId));
            var batch = await db.BulkImportBatches.SingleAsync(b => b.Id == batchId);
            Assert.Equal(("data.csv", 1, 0, AdminDemoAuthHandler.DemoAdminId), (batch.FileName, batch.CreatedCount, batch.UpdatedCount, batch.ActorUserId!.Value));
            Assert.Equal(2, await db.AuditLogs.CountAsync(a => a.Action == "BulkImportApplied"));
        }

        // The first batch's project has changed since, so its undo is refused and says which
        res = await client.PostAsync($"/api/bulk-import/batches/{batchId}/undo", null);
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("Contoso: Healthcheck 2025", (string)(await res.Content.ReadFromJsonAsync<JsonObject>())!["conflicts"]![0]!);

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/bulk-import/batches/{secondId}/undo", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/api/bulk-import/batches/{secondId}/undo", null)).StatusCode);
        await using (var db = Db()) Assert.Equal(10, (await db.ConsultancyProjects.SingleAsync()).EstimatedHours);

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/bulk-import/batches/{batchId}/undo", null)).StatusCode);
        await using (var db = Db())
        {
            Assert.NotNull((await db.ConsultancyProjects.SingleAsync()).ArchivedAt);
            Assert.Equal(2, await db.AuditLogs.CountAsync(a => a.Action == "BulkImportUndone"));
        }
    }

    [Fact]
    public async Task Undoing_an_update_restores_the_old_values_and_the_account_manager_stamp()
    {
        await SeedAsync();
        var client = Client();
        var res = await client.PostAsync("/api/bulk-import/apply", Csv("customers", "ServiceNow ID,Account manager,Billing schedule\nSN-1,Robin,3 Years\n"));
        var batchId = (Guid)(await res.Content.ReadFromJsonAsync<JsonObject>())!["batchId"]!;
        await using (var db = Db())
        {
            var a = await db.Accounts.SingleAsync(x => x.Id == Contoso);
            Assert.Equal(("Robin", "3 Years"), (a.AccountManager, a.BillingSchedule));
            Assert.NotNull(a.AccountManagerSetLocallyAt);
        }
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/bulk-import/batches/{batchId}/undo", null)).StatusCode);
        await using (var db = Db())
        {
            var a = await db.Accounts.SingleAsync(x => x.Id == Contoso);
            Assert.Equal(("Pat", null, null), (a.AccountManager, a.BillingSchedule, a.AccountManagerSetLocallyAt));
        }
    }

    [Fact]
    public async Task Retired_rows_retire_as_the_app_does_never_un_retire_and_undo_restores()
    {
        await SeedAsync();
        var earlier = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await using (var db = Db())
        {
            db.Accounts.Add(new SharedAccount { Id = Guid.NewGuid(), Name = "Northwind", RetiredAt = earlier, RetiredReason = "Left", IsActive = false });
            await db.SaveChangesAsync();
        }
        var client = Client();
        // Contoso is retired, Fabrikam is left alone (blank), Northwind is not un-retired, Tailspin is created retired
        const string csv = "Name,Status,Reason\nContoso,Inactive,\nFabrikam,,Ignored\nNorthwind,Active,\nTailspin,yes,Contract ended\n";

        var rows = (await (await client.PostAsync("/api/bulk-import/preview", Csv("customers", csv))).Content.ReadFromJsonAsync<JsonObject>())!["rows"]!.AsArray();
        Assert.Equal(["update", "skip", "skip", "create"], rows.Select(r => (string)r!["action"]!));
        Assert.Equal(("No", "Yes"), ((string)rows[0]!["changes"]!["retired"]!["from"]!, (string)rows[0]!["changes"]!["retired"]!["to"]!));
        Assert.Equal("Inactive in Power Platform", (string)rows[0]!["changes"]!["retiredReason"]!["to"]!);

        var res = await client.PostAsync("/api/bulk-import/apply", Csv("customers", csv));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var batchId = (Guid)(await res.Content.ReadFromJsonAsync<JsonObject>())!["batchId"]!;
        await using (var db = Db())
        {
            var a = await db.Accounts.SingleAsync(x => x.Id == Contoso);
            Assert.NotNull(a.RetiredAt);
            Assert.Equal((AdminDemoAuthHandler.DemoAdminId, "Inactive in Power Platform", false), (a.RetiredByUserId!.Value, a.RetiredReason, a.IsActive));
            Assert.Null((await db.Accounts.SingleAsync(x => x.Id == Fabrikam)).RetiredAt);
            Assert.Equal(earlier, (await db.Accounts.SingleAsync(x => x.Name == "Northwind")).RetiredAt);
            var t = await db.Accounts.SingleAsync(x => x.Name == "Tailspin");
            Assert.Equal((true, "Contract ended", false), (t.RetiredAt is not null, t.RetiredReason, t.IsActive));
            Assert.Equal(2, await db.AuditLogs.CountAsync(x => x.Action == "AccountRetired"));
        }

        // A retired customer is still found by name: no duplicate, and its records import
        res = await client.PostAsync("/api/bulk-import/preview", Csv("customers", csv));
        Assert.All((await res.Content.ReadFromJsonAsync<JsonObject>())!["rows"]!.AsArray(), r => Assert.Equal("skip", (string)r!["action"]!));
        foreach (var (kind, file) in new[]
        {
            ("contacts", "Customer,Full name\nNorthwind,Sam Reed\n"),
            ("consultancy", "Customer,Project name,CJT\nNorthwind,Review,Casey Jay\n"),
            ("tasks", "Customer,Project name,Task name\nNorthwind,Review,Kick off\n"),
            ("renewals", "Customer,Start date,End date\nNorthwind,2025-01-01,2026-01-01\n"),
        })
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/bulk-import/apply", Csv(kind, file))).StatusCode);
        await using (var db = Db())
        {
            db.Products.Add(new SharedProduct { Id = Guid.NewGuid(), ProductName = "Widget" });
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/bulk-import/apply", Csv("products", "Customer,Product\nNorthwind,Widget\n"))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/bulk-import/batches/{batchId}/undo", null)).StatusCode);
        await using (var db = Db())
        {
            var a = await db.Accounts.SingleAsync(x => x.Id == Contoso);
            Assert.Equal((null, null, null, true), (a.RetiredAt, a.RetiredByUserId, a.RetiredReason, a.IsActive));
            Assert.NotNull((await db.Accounts.SingleAsync(x => x.Name == "Tailspin")).ArchivedAt);
            Assert.Equal(1, await db.AuditLogs.CountAsync(x => x.Action == "AccountReinstated"));
        }
    }

    // db/161: the Platform column sets the main platform, "Platforms" the whole list, and an undo puts both back
    [Fact]
    public async Task Customers_import_takes_several_platforms_and_undoes_them()
    {
        await SeedAsync();
        await using (var db = Db())
        {
            db.LookupCatalog.AddRange(new[] { ("Platform", "Snow Atlas"), ("Platform", "Dex"), ("Platform", "Xensam"), ("PlatformLocation", "UK South") }
                .Select(l => new SamLookupItem { Id = Guid.NewGuid(), Category = l.Item1, Code = l.Item2, DisplayName = l.Item2, IsActive = true }));
            await db.SaveChangesAsync();
        }
        var client = Client();
        async Task<string> Apply(string csv)
        {
            var res = await client.PostAsync("/api/bulk-import/apply", Csv("customers", csv));
            var body = await res.Content.ReadAsStringAsync();
            Assert.True(res.IsSuccessStatusCode, body);
            return (string)JsonNode.Parse(body)!["batchId"]!;
        }
        async Task<(string Main, string Others)> Saved()
        {
            await using var db = Db();
            var names = await db.LookupCatalog.ToDictionaryAsync(l => l.Id, l => l.DisplayName);
            var p = await db.AccountProfiles.SingleAsync(x => x.AccountId == Contoso);
            var others = await db.AccountPlatforms.Where(x => x.AccountId == Contoso && !x.IsMain).OrderBy(x => x.Platform).ToListAsync();
            string Name(Guid? id) => id is Guid g ? names[g] : "";
            return ($"{Name(p.PlatformLookupId)}:{Name(p.PlatformLocationLookupId)}", string.Join("; ", others.Select(o => $"{o.Platform}:{o.Location}")));
        }

        await Apply("Name,Platforms\nContoso,dex; snow atlas:uk south\n");
        Assert.Equal(("Dex:", "Snow Atlas:UK South"), await Saved());

        // The old column replaces the main platform and keeps the others
        await Apply("Name,Platform\nContoso,Xensam\n");
        Assert.Equal(("Xensam:", "Snow Atlas:UK South"), await Saved());

        var bad = await client.PostAsync("/api/bulk-import/apply", Csv("customers", "Name,Platforms\nContoso,Nonsense; Dex:UK South\n"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.StatusCode);

        await Apply("Name,Platforms\nContoso,Dex; Xensam\n");
        Assert.Equal(("Xensam:", "Dex:"), await Saved());      // the current main one stays main

        var replaced = await Apply("Name,Platforms\nContoso,Dex\n");
        Assert.Equal(("Dex:", ""), await Saved());
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/bulk-import/batches/{replaced}/undo", null)).StatusCode);
        Assert.Equal(("Xensam:", "Dex:"), await Saved());
    }

    // Issue #553: survey answers find the contact by email or name, are checked like the form, and a second import of the same file changes nothing
    [Fact]
    public async Task Survey_answers_import_matches_contacts_checks_scores_and_undoes()
    {
        await SeedAsync();
        var client = Client();
        var rows = (await (await client.PostAsync("/api/bulk-import/preview", Csv("surveys",
            "Customer,Contact,Survey type,Score,Answered on,Comment\n"
            + "Contoso,alex@contoso.example,nps,9,2026-11-01,Great\n"
            + "Contoso,Nobody Here,NPS,9,2026-11-01,\n"
            + "Contoso,Alex Doe,CSAT,7,2026-11-01,\n"
            + "Contoso,Alex Doe,Stars,3,2026-11-01,\n"
            + "Fabrikam,Alex Doe,NPS,5,2026-11-01,\n"))).Content.ReadFromJsonAsync<JsonObject>())!["rows"]!.AsArray();
        Assert.Equal(["create", "error", "error", "error", "error"], rows.Select(r => (string)r!["action"]!));
        Assert.Equal("Alex Doe", (string)rows[0]!["changes"]!["contact"]!["to"]!);
        Assert.Equal("Contoso has no contact called Nobody Here. Add the contact first.", (string)rows[1]!["errors"]![0]!);
        Assert.Equal("A CSAT score is a whole number from 1 to 5.", (string)rows[2]!["errors"]![0]!);
        Assert.Equal("Survey type must be NPS or CSAT.", (string)rows[3]!["errors"]![0]!);
        Assert.StartsWith("Fabrikam has no contact", (string)rows[4]!["errors"]![0]!);

        const string file = "Customer,Contact,Survey type,Score,Answered on\nContoso,Alex Doe,NPS,9,2026-11-01\n";
        var res = await client.PostAsync("/api/bulk-import/apply", Csv("surveys", file));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var batchId = (Guid)(await res.Content.ReadFromJsonAsync<JsonObject>())!["batchId"]!;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/bulk-import/apply", Csv("surveys", file))).StatusCode);   // nothing to import
        await using (var db = Db())
        {
            var answer = await db.ContactSurveyResponses.SingleAsync();
            Assert.Equal(("NPS", 9, new DateOnly(2026, 11, 1), "Import"), (answer.SurveyType, answer.Score, answer.RespondedOn, answer.Source));
        }
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/bulk-import/batches/{batchId}/undo", null)).StatusCode);
        await using (var db = Db()) Assert.NotNull((await db.ContactSurveyResponses.SingleAsync()).ArchivedAt);
    }

    // Issue #535: ITXM specialist is any typed name, replaces the old user, and the undo puts the user back
    [Fact]
    public async Task Itxm_specialist_is_a_typed_name_that_replaces_the_old_user_until_undone()
    {
        await SeedAsync();
        var oldUser = Guid.NewGuid();
        await using (var db = Db())
        {
            db.AccountProfiles.Add(new SamAccountProfile { AccountId = Contoso, ItxmSpecialistUserId = oldUser, ItxmSpecialist = "Old Person" });
            await db.SaveChangesAsync();
        }
        var client = Client();
        var preview = (await (await client.PostAsync("/api/bulk-import/preview", Csv("customers", "ServiceNow ID,ITXM\nSN-1,old  PERSON\n")))
            .Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("skip", (string)preview["rows"]![0]!["action"]!);   // the same name in other letters is no change

        var res = await client.PostAsync("/api/bulk-import/apply", Csv("customers", "ServiceNow ID,ITXM\nSN-1,Dana Free\n"));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var batchId = (Guid)(await res.Content.ReadFromJsonAsync<JsonObject>())!["batchId"]!;
        await using (var db = Db())
        {
            var p = await db.AccountProfiles.SingleAsync(x => x.AccountId == Contoso);
            Assert.Equal(("Dana Free", null), (p.ItxmSpecialist, p.ItxmSpecialistUserId));
        }
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/bulk-import/batches/{batchId}/undo", null)).StatusCode);
        await using (var db = Db())
        {
            var p = await db.AccountProfiles.SingleAsync(x => x.AccountId == Contoso);
            Assert.Equal(("Old Person", oldUser), (p.ItxmSpecialist, p.ItxmSpecialistUserId));
        }
    }

    [Fact]
    public async Task Saved_mappings_are_kept_per_record_type()
    {
        await SeedAsync();
        var client = Client();
        var res = await client.PutAsJsonAsync("/api/bulk-import/mappings", new { recordType = "contacts", name = "Old CRM", mapping = new Dictionary<string, string> { ["Who"] = "fullName" } });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/bulk-import/mappings",
            new { recordType = "contacts", name = "Bad", mapping = new Dictionary<string, string> { ["Who"] = "accountManagerSetLocallyAt" } })).StatusCode);
        var get = await client.GetFromJsonAsync<JsonObject>("/api/bulk-import");
        Assert.Equal("fullName", (string)get!["mappings"]!["contacts"]!["Old CRM"]!["Who"]!);
        await client.DeleteAsync("/api/bulk-import/mappings/contacts/Old%20CRM");
        get = await client.GetFromJsonAsync<JsonObject>("/api/bulk-import");
        Assert.Empty(get!["mappings"]!["contacts"]!.AsObject());
    }

    // ------------------------------------------------------------ permission and limits

    [Theory]
    [InlineData("CJT")]
    [InlineData("Lead")]
    [InlineData("ReadOnly")]
    public async Task Only_admins_hold_the_bulk_data_permission(string role)
    {
        await SeedAsync();
        var client = Client(role);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/bulk-import")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/bulk-import/apply", Csv("customers", "Name\nEvil\n"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/api/bulk-import/batches/{Guid.NewGuid()}/undo", null)).StatusCode);
        await using var db = Db();
        Assert.Equal(2, await db.Accounts.CountAsync());
    }

    [Fact]
    public async Task Files_over_the_row_cap_or_size_limit_are_refused()
    {
        await SeedAsync();
        var client = Client();
        var tooMany = "Name\n" + string.Concat(Enumerable.Range(0, BulkImport.MaxRows + 1).Select(i => $"C{i}\n"));
        var res = await client.PostAsync("/api/bulk-import/preview", Csv("customers", tooMany));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("rows", (string)(await res.Content.ReadFromJsonAsync<JsonObject>())!["error"]!);

        res = await client.PostAsync("/api/bulk-import/preview", Form("customers", "big.csv", new byte[BulkImport.MaxFileBytes + 1]));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Cell_text_is_kept_as_text_never_run_as_html()
    {
        await SeedAsync();
        var res = await Client().PostAsync("/api/bulk-import/apply", Csv("customers", "Name\n<img src=x onerror=alert(1)>\n=HYPERLINK(\"x\")\n"));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        await using var db = Db();
        Assert.True(await db.Accounts.AnyAsync(a => a.Name == "<img src=x onerror=alert(1)>"));
    }

    // ------------------------------------------------------------ issue #487: more fields, lookups, suggestions

    [Fact]
    public void Power_platform_headers_are_suggested_by_name_and_its_system_columns_left_out()
    {
        var map = BulkImport.AutoMap(BulkImport.FindType("customers")!,
            ["(Do Not Modify) Account", "(Do Not Modify) Row Checksum", "cr4f2_accountname", "Managed Service Tier", "Managed Service", "Platform Location", "Created On"]);
        Assert.Equal(new Dictionary<string, string>
        {
            ["cr4f2_accountname"] = "name",
            ["Managed Service Tier"] = "managedServiceType",
            ["Managed Service"] = "managedService",
            ["Platform Location"] = "platformLocation",
        }, map);
    }

    [Fact]
    public async Task Tasks_products_and_projects_resolve_people_projects_and_products_and_report_each_bad_row()
    {
        await SeedAsync();
        var jo = Guid.NewGuid();
        await using (var db = Db())
        {
            db.Users.Add(new SharedUser { Id = jo, FullName = "Jo Park", Email = "jo.park@example.com", TeamName = "SAM Technical" });
            db.Users.Add(new SharedUser { Id = Guid.NewGuid(), FullName = "Max Gone", Email = "max@example.com", CanBeAssigned = false });
            db.ConsultancyProjects.Add(new SamConsultancyProject { Id = Guid.NewGuid(), AccountId = Contoso, ProjectName = "Migration 2026" });
            db.Products.Add(new SharedProduct { Id = Guid.NewGuid(), ProductName = "Snow Atlas Core" });
            await db.SaveChangesAsync();
        }
        var client = Client();

        var tasks = "Account Name,Project,Task,Task Status,Hours,Assigned To,Booked\n"
            + "Contoso,Migration 2026,Kick-off,In Progress,4,jo.park@example.com,2026-01-15\n"
            + "Contoso,Migration 2026,Wrap-up,Done,2,Nobody Known,\n"
            + "Contoso,No Such Project,Scoping call,New,1,,\n"
            + "Contoso,Migration 2026,Handover,New,1,Max Gone,\n";
        var body = (await (await client.PostAsync("/api/bulk-import/preview", Csv("tasks", tasks))).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(7, body["mapping"]!.AsObject().Count);
        var rows = body["rows"]!.AsArray();
        Assert.Equal("create", (string)rows[0]!["action"]!);
        Assert.Equal("Jo Park", (string)rows[0]!["changes"]!["assignedTo"]!["to"]!);
        var second = rows[1]!["errors"]!.AsArray().Select(e => (string)e!).ToList();
        Assert.Contains(second, e => e.StartsWith("Assigned to: no Sync user is called Nobody Known."));
        Assert.Contains(second, e => e.StartsWith("Status must be one of"));
        Assert.Equal("Contoso has no consultancy project called No Such Project.", (string)rows[2]!["errors"]![0]!);
        Assert.Equal("Assigned to: Max Gone can't be assigned work in Sync.", (string)rows[3]!["errors"]![0]!); // issue #486

        var res = await client.PostAsync("/api/bulk-import/apply", Csv("tasks", "Account Name,Project,Task,Task Status,Hours,Assigned To,Booked\n"
            + "Contoso,Migration 2026,Kick-off,In Progress,4,Jo Park,2026-01-15\n"));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        await using (var db = Db())
        {
            var task = await db.ConsultancyTasks.SingleAsync();
            var project = await db.ConsultancyProjects.SingleAsync();
            Assert.Equal(("Kick-off", "In Progress", 4, jo, project.Id), (task.TaskName, task.StatusCode, task.EstimatedHours, task.AssignedUserId!.Value, task.ProjectId!.Value));
        }

        rows = (await (await client.PostAsync("/api/bulk-import/preview",
            Csv("products", "Customer,Product Name,Order Number,Aggregation Test,Portal Test\nContoso,snow atlas core,ORD-1,yes,no\nContoso,Unknown Thing,,,\n"))).Content.ReadFromJsonAsync<JsonObject>())!["rows"]!.AsArray();
        Assert.Equal(("create", "Contoso: Snow Atlas Core"), ((string)rows[0]!["action"]!, (string)rows[0]!["key"]!));
        Assert.Equal("No product called Unknown Thing is in the product catalogue.", (string)rows[1]!["errors"]![0]!);

        // The project form's own rules (issue #410) now apply to imported projects too
        rows = (await (await client.PostAsync("/api/bulk-import/preview",
            Csv("consultancy", "Customer,Project name,Status,Consultant,CJT\nContoso,Healthcheck 2026,Blocked,Jo Park,Casey Jay\nContoso,Upgrade 2026,New,JO PARK,Casey Jay\n"))).Content.ReadFromJsonAsync<JsonObject>())!["rows"]!.AsArray();
        Assert.StartsWith("Status must be one of", (string)rows[0]!["errors"]![0]!);
        Assert.Equal("Jo Park", (string)rows[1]!["changes"]!["consultant"]!["to"]!);
    }

    [Fact]
    public async Task A_power_platform_customer_export_maps_fourteen_fields_and_saves_and_undoes_them_on_real_postgres()
    {
        var server = TestEnvironment.Postgres;
        var dbName = $"import_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(server) { Database = dbName, Pooling = false }.ConnectionString;
        await PgExecute(server, $"CREATE DATABASE {dbName}");
        try
        {
            // The same scripts, in the same order, as db/apply-db.ps1 runs (see DbScriptsSchemaTests)
            var skipped = new[] { "003_seed_dev_data.sql", "007_orbit_seed_demo.sql", "014_password_rules_everyone_rechooses.sql" };
            foreach (var script in Directory.GetFiles(Path.Combine(RepositoryRoot(), "db"), "*.sql")
                         .Where(f => char.IsAsciiDigit(Path.GetFileName(f)[0]) && !skipped.Contains(Path.GetFileName(f))).Order(StringComparer.Ordinal))
                await PgExecute(connection, await File.ReadAllTextAsync(script));

            Guid robin = Guid.NewGuid(), kim = Guid.NewGuid(), northwind = Guid.NewGuid();
            SamSyncDbContext Pg() => new(new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(connection).Options);
            await using (var db = Pg())
            {
                db.Users.Add(new SharedUser { Id = AdminDemoAuthHandler.DemoAdminId, FullName = "Test Admin", Email = "admin@example.com", AppRole = "Admin" });
                db.Users.Add(new SharedUser { Id = robin, FullName = "Robin Vale", Email = "robin.vale@example.com", AppRole = "CJT" });
                db.Users.Add(new SharedUser { Id = kim, FullName = "Kim Ash", Email = "kim.ash@example.com", AppRole = "Consultant" });
                db.Accounts.Add(new SharedAccount { Id = northwind, Name = "Northwind Traders", ServicenowAccountId = "SN-NW-1" });
                await db.SaveChangesAsync();
            }

            // Made-up records, laid out like a Dataverse "Export to Excel" of accounts
            const string header = "(Do Not Modify) Account,(Do Not Modify) Row Checksum,Account Name,ServiceNow ID,Owner,Customer Type,Platform,Platform Location,"
                + "Managed Service,Managed Service Tier,Device Count,Next Renewal,Intelligence Analyst,CJT Contact,Vendors,Billing Schedule,Created On\n";
            var good = $"{Guid.NewGuid()},aGVsbG8=,Northwind Traders,SN-NW-1,Sam Field,Platform,Snow Atlas,UK South,No,,1200,2027-03-31,Kim Ash,robin.vale@example.com,\"Microsoft, Adobe\",1 Year,2024-05-01T09:00:00Z\n"
                + $"{Guid.NewGuid()},d29ybGQ=,Tailspin Toys,SN-TT-2,Ari Lake,Intelligence,Flexera One,,No,,350,31/12/2026,,Robin Vale,Oracle,3 Years,2024-06-01T09:00:00Z\n";
            var bad = $"{Guid.NewGuid()},Zm9v,Fourth Coffee,SN-FC-3,,Retail,Snow Atlas,Local,No,,-5,,Lee Nobody,Nobody Known,,,2024-07-01T09:00:00Z\n";
            var client = Client(postgres: connection);

            var body = (await (await client.PostAsync("/api/bulk-import/preview", Csv("customers", header + good + bad))).Content.ReadFromJsonAsync<JsonObject>())!;
            var mapping = body["mapping"]!.AsObject();
            Assert.Equal(14, mapping.Count);
            Assert.Equal("managedServiceType", (string)mapping["Managed Service Tier"]!);
            Assert.False(mapping.ContainsKey("(Do Not Modify) Account"));
            Assert.False(mapping.ContainsKey("Created On"));
            var rows = body["rows"]!.AsArray();
            Assert.Equal(["update", "create", "error"], rows.Select(r => (string)r!["action"]!));
            Assert.Equal("Robin Vale", (string)rows[0]!["changes"]!["cjtContact"]!["to"]!);
            Assert.Equal("Kim Ash", (string)rows[0]!["changes"]!["intelligenceAnalyst"]!["to"]!);
            var errors = rows[2]!["errors"]!.AsArray().Select(e => (string)e!).ToList();
            Assert.Contains(errors, e => e.StartsWith("Intelligence analyst: no Sync user is called Lee Nobody."));
            Assert.Contains(errors, e => e.StartsWith("CJT contact: no Sync user is called Nobody Known."));
            Assert.Contains(errors, e => e.StartsWith("Platform location for Snow Atlas must be one of"));
            Assert.Contains(errors, e => e.StartsWith("Customer type must be one of"));
            Assert.Contains("Device count must be a whole number.", errors);

            var res = await client.PostAsync("/api/bulk-import/apply", Csv("customers", header + good));
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            var batchId = (Guid)(await res.Content.ReadFromJsonAsync<JsonObject>())!["batchId"]!;
            await using (var db = Pg())
            {
                var platforms = await db.LookupCatalog.Where(l => l.Category == "Platform" || l.Category == "PlatformLocation").ToDictionaryAsync(l => l.DisplayName, l => l.Id);
                var nw = await db.Accounts.SingleAsync(a => a.Id == northwind);
                Assert.Equal(("Sam Field", "1 Year"), (nw.AccountManager, nw.BillingSchedule));
                Assert.NotNull(nw.AccountManagerSetLocallyAt);
                var p = await db.AccountProfiles.SingleAsync(x => x.AccountId == northwind);
                Assert.Equal((platforms["Snow Atlas"], platforms["UK South"], false, (string?)null, 1200, new DateOnly(2027, 3, 31), kim, robin),
                    (p.PlatformLookupId!.Value, p.PlatformLocationLookupId!.Value, p.IsManagedService, p.ManagedServiceType, p.DeviceCount!.Value, p.NextRenewalDate!.Value, p.IntelAnalystUserId!.Value, p.CjtContactUserId!.Value));
                Assert.Equal(["Microsoft", "Adobe"], JsonSerializer.Deserialize<string[]>(p.IntelVendorsJson)!);
                Assert.NotNull(p.DeviceCountSetAt);

                var tt = await db.Accounts.SingleAsync(a => a.Name == "Tailspin Toys");
                var tp = await db.AccountProfiles.SingleAsync(x => x.AccountId == tt.Id);
                Assert.Equal(("SN-TT-2", "Intelligence", platforms["Flexera One"], 350, new DateOnly(2026, 12, 31), robin),
                    (tt.ServicenowAccountId, tp.CustomerType, tp.PlatformLookupId!.Value, tp.DeviceCount!.Value, tp.NextRenewalDate!.Value, tp.CjtContactUserId!.Value));
            }

            // Postgres gives the vendor list back as ["Microsoft", "Adobe"]: still the batch's own value, so the undo goes ahead
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/bulk-import/batches/{batchId}/undo", null)).StatusCode);
            await using (var db = Pg())
            {
                var nw = await db.Accounts.SingleAsync(a => a.Id == northwind);
                Assert.Equal((null, null, null), (nw.AccountManager, nw.BillingSchedule, nw.AccountManagerSetLocallyAt));
                var p = await db.AccountProfiles.SingleAsync(x => x.AccountId == northwind);
                Assert.Equal((null, false, null, null, null), (p.PlatformLookupId, p.IsManagedService, p.DeviceCount, p.CjtContactUserId, p.DeviceCountSetAt));
                Assert.Empty(JsonSerializer.Deserialize<string[]>(p.IntelVendorsJson)!);
                Assert.NotNull((await db.Accounts.SingleAsync(a => a.Name == "Tailspin Toys")).ArchivedAt);
            }

            // db/161 for real: a new customer with a list, then a swap of the main one and its undo
            async Task<string> PlatformsOf(string customer)
            {
                await using var db = Pg();
                var id = (await db.Accounts.SingleAsync(a => a.Name == customer && a.ArchivedAt == null)).Id;
                var list = await db.AccountPlatforms.Where(x => x.AccountId == id).ToListAsync();
                return string.Join("; ", list.OrderByDescending(x => x.IsMain).ThenBy(x => x.Platform).Select(x => $"{x.Platform}:{x.Location}{(x.IsMain ? "*" : "")}"));
            }
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/bulk-import/apply", Csv("customers", "Name,Platforms\nWingtip,Snow Atlas:UK South; Dex\n"))).StatusCode);
            Assert.Equal("Snow Atlas:UK South*; Dex:", await PlatformsOf("Wingtip"));
            var swap = await client.PostAsync("/api/bulk-import/apply", Csv("customers", "Name,Platform,Platforms\nWingtip,Dex,Snow Atlas:UK South; Dex\n"));
            Assert.True(swap.IsSuccessStatusCode, await swap.Content.ReadAsStringAsync());
            var swapId = (Guid)(await swap.Content.ReadFromJsonAsync<JsonObject>())!["batchId"]!;
            Assert.StartsWith("Dex:", await PlatformsOf("Wingtip"));
            Assert.EndsWith("Snow Atlas:UK South", await PlatformsOf("Wingtip"));
            var undo = await client.PostAsync($"/api/bulk-import/batches/{swapId}/undo", null);
            Assert.True(undo.IsSuccessStatusCode, await undo.Content.ReadAsStringAsync());
            Assert.Equal("Snow Atlas:UK South*; Dex:", await PlatformsOf("Wingtip"));

            await using (var db = Pg())
            {
                // Issue #553: a survey answers batch passes db/138's record type check and lands in the view ORBIT reads
                db.Contacts.Add(new SharedContact { Id = Guid.NewGuid(), AccountId = northwind, FullName = "Dana Reed", Email = "dana@northwind.example", AccountPermission = "User" });
                await db.SaveChangesAsync();
            }
            var today = DateTime.UtcNow.ToString("yyyy-MM-dd");
            res = await client.PostAsync("/api/bulk-import/apply", Csv("surveys", $"Customer,Contact,Survey type,Score,Answered on\nNorthwind Traders,dana@northwind.example,nps,10,{today}\nNorthwind Traders,Dana Reed,CSAT,4,{today}\n"));
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            await using (var conn = new NpgsqlConnection(connection))
            {
                await conn.OpenAsync();
                await using var cmd = new NpgsqlCommand($"SELECT nps, csat_average FROM shared.account_survey_summary WHERE account_id = '{northwind}'", conn);
                await using var r = await cmd.ExecuteReaderAsync();
                Assert.True(await r.ReadAsync());
                Assert.Equal((100, 4.0m), (r.GetInt32(0), r.GetDecimal(1)));
            }
            // Retiring and its undo survive the round trip through timestamptz
            res = await client.PostAsync("/api/bulk-import/apply", Csv("customers", "Name,Status\nNorthwind Traders,Inactive\n"));
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            batchId = (Guid)(await res.Content.ReadFromJsonAsync<JsonObject>())!["batchId"]!;
            await using (var db = Pg()) Assert.NotNull((await db.Accounts.SingleAsync(a => a.Id == northwind)).RetiredAt);
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/bulk-import/batches/{batchId}/undo", null)).StatusCode);
            await using (var db = Pg()) Assert.Null((await db.Accounts.SingleAsync(a => a.Id == northwind)).RetiredAt);
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await PgExecute(server, $"DROP DATABASE IF EXISTS {dbName} WITH (FORCE)");
        }
    }

    private static async Task PgExecute(string connection, string sql)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "db"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Could not find the repository root (a folder with db/).");
    }

    private static byte[] Xlsx()
    {
        using var ms = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
        {
            var book = doc.AddWorkbookPart();
            book.Workbook = new Workbook();
            var strings = book.AddNewPart<SharedStringTablePart>();
            strings.SharedStringTable = new SharedStringTable(new SharedStringItem(new Text("Name")), new SharedStringItem(new Text("Contoso")));
            var sheet = book.AddNewPart<WorksheetPart>();
            static Cell Shared(string r, int i) => new() { CellReference = r, DataType = CellValues.SharedString, CellValue = new CellValue(i.ToString()) };
            sheet.Worksheet = new Worksheet(new SheetData(
                new Row(Shared("A1", 0), new Cell { CellReference = "B1", DataType = CellValues.InlineString, InlineString = new InlineString(new Text("Hours")) },
                    new Cell { CellReference = "C1", DataType = CellValues.InlineString, InlineString = new InlineString(new Text("Booked")) }),
                new Row(Shared("A2", 1), new Cell { CellReference = "C2", CellValue = new CellValue("45658") })));
            book.Workbook.AppendChild(new Sheets(new Sheet { Id = book.GetIdOfPart(sheet), SheetId = 1, Name = "Data" }));
        }
        return ms.ToArray();
    }

    private sealed class RoleAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, AdminDemoAuthHandler.DemoAdminId.ToString()),
                new Claim(ClaimTypes.Name, "Test Admin"),
                new Claim(ClaimTypes.Role, _role),
            ], AdminSignedCookieAuthHandler.SchemeName);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), AdminSignedCookieAuthHandler.SchemeName)));
        }
    }
}
