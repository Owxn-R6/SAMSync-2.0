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
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>Issue #403: the Admin console import. Dry run writes nothing, apply is one audited batch, undo refuses changed records.</summary>
public sealed class BulkImportTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static string _role = "Admin";
    private readonly string _dbName = $"bulk-{Guid.NewGuid():N}";
    private static readonly Guid Contoso = Guid.NewGuid();
    private static readonly Guid Fabrikam = Guid.NewGuid();

    private PlatformDbContext Db() => new(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(_dbName).Options);

    private HttpClient Client(string role = "Admin")
    {
        _role = role;
        var name = _dbName;
        return factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=5432;Database=fake_db;Username=fake;Password=fake");
            builder.UseSetting("AUTH_SIGNING_KEY", "test-signing-key-at-least-32-chars-0123456789");
            builder.ConfigureTestServices(services =>
            {
                foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService) || d.ServiceType == typeof(PlatformDbContext)
                             || (d.ServiceType.IsGenericType && d.ServiceType.GenericTypeArguments.Contains(typeof(PlatformDbContext)))).ToList())
                    services.Remove(d);
                services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(name));
                services.AddTransient<RoleAuthHandler>();
                services.PostConfigure<AuthenticationOptions>(o =>
                {
                    if (o.SchemeMap.TryGetValue(AdminSignedCookieAuthHandler.SchemeName, out var scheme)) scheme.HandlerType = typeof(RoleAuthHandler);
                });
            });
        }).CreateBrowserClient();
    }

    private async Task SeedAsync()
    {
        await using var db = Db();
        db.Accounts.AddRange(
            new SharedAccount { Id = Contoso, Name = "Contoso", ServicenowAccountId = "SN-1", AccountManager = "Pat" },
            new SharedAccount { Id = Fabrikam, Name = "Fabrikam" });
        db.Contacts.Add(new SharedContact { Id = Guid.NewGuid(), AccountId = Contoso, FullName = "Alex Doe", Email = "alex@contoso.example", AccountPermission = "User" });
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
            Csv("customers", "ServiceNow ID,Name,Account manager\nSN-1,Contoso Ltd,Pat\n,Fabrikam,Sam\n,Fabrikam,Pat\nSN-9,Northwind,\n,,Jo\n"));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var rows = (await res.Content.ReadFromJsonAsync<JsonObject>())!["rows"]!.AsArray();
        Assert.Equal(["update", "update", "error", "create", "error"], rows.Select(r => (string)r!["action"]!));
        Assert.Equal("Contoso", (string)rows[0]!["changes"]!["name"]!["from"]!); // renamed, matched by ServiceNow ID
        Assert.Contains("same record", (string)rows[2]!["errors"]![0]!);
        Assert.Contains("Account name is required.", rows[4]!["errors"]!.AsArray().Select(e => (string)e!));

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
        Assert.StartsWith("Account permission must be one of", (string)rows[3]!["errors"]![0]!);

        await using var db = Db();
        Assert.Equal("User", (await db.Contacts.SingleAsync()).AccountPermission);
        Assert.Empty(db.BulkImportBatches);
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

    // ------------------------------------------------------------ apply and undo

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

        res = await client.PostAsync("/api/bulk-import/apply", Csv("consultancy", "Customer,Project name,Hours,Chargeable,Revenue\nContoso,Healthcheck 2025,10,yes,\"1,500.50\"\n"));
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
