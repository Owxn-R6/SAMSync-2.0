using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SamSync.Api.Auth;
using SamSync.Api.Controllers;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;
using Row = SamSyncOrbit.SharedData.ProblemSuggestions.CaseRow;

namespace SamSync.Api.Tests;

/// <summary>Issue #485: the suggestion rules, and problems with their linked cases, suggestions and audit trail.</summary>
public sealed class ProblemSuggestionRuleTests
{
    private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid(), C = Guid.NewGuid();

    private static Row Case(Guid account, string shortDescription, string? category = null, string? sub = null, string? description = null)
        => new(Guid.NewGuid(), account, shortDescription, description, category, sub);

    [Fact]
    public void Similar_short_descriptions_across_two_customers_make_one_suggestion_labelled_by_their_shared_words()
    {
        var cases = new[]
        {
            Case(A, "Agents not reporting inventory since Tuesday"),
            Case(B, "Inventory agents not reporting"),
            Case(A, "Agents not reporting inventory again"),
            Case(C, "Password reset for new starter"),
        };
        var found = Assert.Single(ProblemSuggestions.Find(cases));
        Assert.Equal((ProblemSuggestions.SimilarText, "agents inventory reporting"), (found.Rule, found.Label));
        Assert.Equal(cases.Take(3).Select(c => c.Id).Order(), found.CaseIds.Order());
    }

    [Fact]
    public void One_customer_alone_is_never_a_suggestion()
    {
        Assert.Empty(ProblemSuggestions.Find([Case(A, "Portal down", "Platform health", "Portal down or not loading"), Case(A, "Portal down again", "Platform health", "Portal down or not loading")]));
    }

    [Fact]
    public void Same_category_and_subcategory_across_customers_is_suggested_but_Other_is_not()
    {
        var found = ProblemSuggestions.Find(
        [
            Case(A, "Slow page", "Platform health", "Portal down or not loading"),
            Case(B, "Cannot log in to the web console", "Platform health", "Portal down or not loading"),
            Case(A, "Quote please", "Other", "Uncategorised"),
            Case(B, "Purchase order", "Other", "Uncategorised"),
        ]);
        var s = Assert.Single(found);
        Assert.Equal((ProblemSuggestions.SameCategory, "Platform health > Portal down or not loading"), (s.Rule, s.Label));
    }

    [Fact]
    public void The_same_error_code_in_the_text_groups_cases_whatever_their_words()
    {
        var found = ProblemSuggestions.Find(
        [
            Case(A, "Azure connector failing", description: "Import stopped with HTTP 401 from the tenant"),
            Case(B, "M365 sync broke overnight", description: "error: 401 when the job runs"),
            Case(C, "Upload fails", description: "Exception 0x80070005 in the log"),
        ]);
        var s = Assert.Single(found);
        Assert.Equal((ProblemSuggestions.SameError, "error 401"), (s.Rule, s.Label));
    }

    [Fact]
    public void Errors_and_tokens_are_normalised()
    {
        Assert.Equal(new[] { "0x80070005", "ORA-12154", "SqlTimeoutException", "error 503" }.Order(),
            ProblemSuggestions.Errors("Got 0x80070005, then ORA-12154 and SqlTimeoutException; status 503").Order());
        Assert.Empty(ProblemSuggestions.Errors("Windows Server 2019 upgrade"));
        Assert.Equal(new[] { "agent", "linux", "scanning", "servers" }.Order(), ProblemSuggestions.Tokens("The Linux agent isn't scanning - 3 servers").Order());
        Assert.False(ProblemSuggestions.Similar(ProblemSuggestions.Tokens("Agent upgrade"), ProblemSuggestions.Tokens("Agent install on new servers")));
    }

    [Fact]
    public void A_signature_ignores_case_order_but_changes_when_a_case_joins()
    {
        var (x, y, z) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var one = new ProblemSuggestions.Candidate("r", "l", [x, y]);
        Assert.Equal(one.Signature, new ProblemSuggestions.Candidate("r", "l", [y, x]).Signature);
        Assert.NotEqual(one.Signature, new ProblemSuggestions.Candidate("r", "l", [x, y, z]).Signature);
    }
}

[Collection("Real PostgreSQL")]   // one at a time: roles belong to the whole server, so parallel db scripts race to create them
public sealed class ProblemsTests
{
    private static int Status(IActionResult r) => r switch
    {
        ObjectResult o => o.StatusCode ?? 200,
        StatusCodeResult s => s.StatusCode,
        _ => 0,
    };

    private static JsonElement Body(IActionResult r) => JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(r).Value, JsonSerializerOptions.Web);

    private static ProblemsController As(SamSyncDbContext db, string email) => new(new ServiceCollection().AddSingleton(db).BuildServiceProvider())
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Email, email), new Claim(ClaimTypes.Role, Roles.Cjt)], "test")) },
        },
    };

    [Fact]
    public Task Problems_suggestions_and_links_work_in_memory()
        => Scenario(new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseInMemoryDatabase($"problems-{Guid.NewGuid():N}").Options));

    [Fact]
    public async Task Problems_suggestions_and_links_work_on_real_postgres_and_script_096_runs_twice()
    {
        var server = TestEnvironment.Postgres;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            await using var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(connection).Options);
            await db.Database.EnsureCreatedAsync();
            var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "096_problems.sql"));
            await Execute(connection, script);
            await Execute(connection, script);
            var matching = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "153_ai_problem_matching.sql"));
            await Execute(connection, matching);
            await Execute(connection, matching);
            await Scenario(db);
        }
        finally
        {
            await Execute(server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task Scenario(SamSyncDbContext db)
    {
        var cjt = new SharedUser { Id = Guid.NewGuid(), FullName = "Casey Cjt", Email = "cjt@example.test" };
        var owner = new SharedUser { Id = Guid.NewGuid(), FullName = "Olive Owner", Email = "owner@example.test" };
        var (contoso, fabrikam) = (new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" }, new SharedAccount { Id = Guid.NewGuid(), Name = "Fabrikam" });
        db.Users.AddRange(cjt, owner);
        db.Accounts.AddRange(contoso, fabrikam);
        var now = DateTimeOffset.UtcNow;
        SharedCase Case(string number, SharedAccount account, string text, int daysAgo = 1, bool vendor = false) => new()
        {
            Id = Guid.NewGuid(), CaseNumber = number, AccountId = account.Id, ShortDescription = text, OpenedAt = now.AddDays(-daysAgo), IsVendorCase = vendor,
            CaseSource = vendor ? "Flexera" : "ServiceNow",
        };
        var c1 = Case("CS001", contoso, "Agents not reporting inventory");
        var c2 = Case("CS002", fabrikam, "Inventory agents not reporting");
        var old = Case("CS003", fabrikam, "Agents not reporting inventory", daysAgo: 45);
        var vendorCase = Case("FX100", contoso, "Vendor: agents not reporting", vendor: true);
        db.Cases.AddRange(c1, c2, old, vendorCase);
        await db.SaveChangesAsync();
        var api = As(db, cjt.Email);

        // The schedule (or Refresh) finds the two recent cases; the 45-day-old one and the vendor case are left out
        Assert.Equal(1, Body(await api.Refresh(default)).GetProperty("added").GetInt32());
        var suggestion = Assert.Single(Body(await api.Suggestions(null, default)).EnumerateArray());
        Assert.Equal(2, suggestion.GetProperty("customerCount").GetInt32());
        var suggestionId = suggestion.GetProperty("id").GetGuid();

        // Dismissed is remembered: running again adds nothing, until a new case joins the group
        Assert.Equal(204, Status(await api.Dismiss(suggestionId, default)));
        Assert.Equal(0, Body(await api.Refresh(default)).GetProperty("added").GetInt32());
        Assert.Empty(Body(await api.Suggestions(null, default)).EnumerateArray());
        var c4 = Case("CS004", contoso, "Agents not reporting inventory today");
        db.Cases.Add(c4);
        await db.SaveChangesAsync();
        Assert.Equal(1, Body(await api.Refresh(default)).GetProperty("added").GetInt32());
        var again = Assert.Single(Body(await api.Suggestions(null, default)).EnumerateArray()).GetProperty("id").GetGuid();

        // Accepting creates the problem with every case linked; its cases are no longer suggested
        var problemId = Body(await api.Accept(again, new(null, "Agents stopped reporting"), default)).GetProperty("problemId").GetGuid();
        Assert.Equal(0, Body(await api.Refresh(default)).GetProperty("open").GetInt32());

        // CJT updates it and links the vendor case; affected customers come from the customer cases only
        Assert.Equal(400, Status(await api.Update(problemId, new("x", null, "Fixed?", null, null, null, null), default)));
        Assert.Equal(400, Status(await api.Update(problemId, new("x", null, null, Guid.NewGuid(), null, null, null), default)));
        Assert.Equal(200, Status(await api.Update(problemId, new("Agents stopped reporting", "Since the 2026 R2 upgrade", "Known error", owner.Id, "Flexera One", "Beacon certificate", "Restart the beacon"), default)));
        Assert.Equal(400, Status(await api.LinkCase(problemId, new(Guid.NewGuid()), default)));
        var detail = Body(await api.LinkCase(problemId, new(vendorCase.Id), default));
        Assert.Equal(("Known error", "Olive Owner"), (detail.GetProperty("status").GetString(), detail.GetProperty("ownerName").GetString()));
        Assert.Equal(3, detail.GetProperty("cases").GetArrayLength());
        Assert.Equal("FX100", Assert.Single(detail.GetProperty("vendorCases").EnumerateArray()).GetProperty("caseNumber").GetString());
        Assert.Equal(new[] { "Contoso", "Fabrikam" }, detail.GetProperty("customers").EnumerateArray().Select(c => c.GetProperty("name").GetString()));

        // The case badge and the customer count read the same list, filtered
        var byCase = Assert.Single(Body(await api.List(c2.Id, null, default)).EnumerateArray());
        Assert.Equal((2, 1, 3), (byCase.GetProperty("customerCount").GetInt32(), byCase.GetProperty("vendorCaseCount").GetInt32(), byCase.GetProperty("caseCount").GetInt32()));
        Assert.Empty(Body(await api.List(old.Id, null, default)).EnumerateArray());
        Assert.Single(Body(await api.List(null, fabrikam.Id, default)).EnumerateArray());

        // A new problem by hand, then deleted (the policy keeps CJT out of Delete; the controller itself archives)
        var made = Body(await api.Create(new("Portal slow", null, null, null, null, null, null, [old.Id]), default)).GetProperty("id").GetGuid();
        Assert.Equal(400, Status(await api.Create(new(" ", null, null, null, null, null, null), default)));
        Assert.Equal(204, Status(await api.Delete(made, default)));
        Assert.Equal(404, Status(await api.Get(made, default)));
        Assert.Equal(200, Status(await api.UnlinkCase(problemId, vendorCase.Id, default)));

        // Issue #682: a later case that looks like the problem is offered for it, and linked only when accepted
        var c5 = Case("CS005", fabrikam, "Agents not reporting inventory");
        db.Cases.Add(c5);
        db.CaseVectors.Add(new SamCaseVector { CaseId = c5.Id, Model = "m", TextHash = "h", Vector = [1, 0] });
        db.AppSettings.Add(new SharedAppSetting { Key = AiMatching.SwitchKey, Value = "true" });
        await db.SaveChangesAsync();
        Assert.Equal(1, Body(await api.Refresh(default)).GetProperty("added").GetInt32());
        var match = Assert.Single(Body(await api.Suggestions(c5.Id, default)).EnumerateArray());
        Assert.Equal((problemId, "Agents stopped reporting", 1),
            (match.GetProperty("problemId").GetGuid(), match.GetProperty("label").GetString(), match.GetProperty("alsoSeenAt").GetInt32()));
        Assert.False(await db.ProblemCases.AnyAsync(l => l.CaseId == c5.Id));
        Assert.Equal(problemId, Body(await api.Accept(match.GetProperty("id").GetGuid(), new(null, null), default)).GetProperty("problemId").GetGuid());
        Assert.Empty(Body(await api.Suggestions(c5.Id, default)).EnumerateArray());

        // Every change is audited, by the person who made it; nothing went to ServiceNow and no case changed
        var actions = await db.AuditLogs.AsNoTracking().Where(a => a.EntitySchema == "samsync").Select(a => new { a.Action, a.ActorUserId }).ToListAsync();
        Assert.All(actions, a => Assert.Equal(cjt.Id, a.ActorUserId));
        foreach (var action in new[] { "ProblemSuggestionDismissed", "ProblemSuggestionAccepted", "ProblemCreated", "ProblemUpdated", "ProblemCaseLinked", "ProblemCaseUnlinked", "ProblemDeleted" })
            Assert.Contains(action, actions.Select(a => a.Action));
        Assert.Equal(0, await db.OutboundSyncJobs.CountAsync());
        Assert.Equal(0, await db.OutboxEvents.CountAsync());
        Assert.All(await db.Cases.AsNoTracking().ToListAsync(), c => Assert.Null(c.UpdatedByUserId));
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
