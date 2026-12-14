using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Orbit.Api.Auth;
using Orbit.Api.Controllers;
using Orbit.Api.Data;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Messaging;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddResponseCompression(o => o.EnableForHttps = true);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddDocumentGenerator(builder.Configuration);

// Same dual-mode start-up as SamSync.Api: a connection string means PostgreSQL + the shared session cookie,
// none means local demo mode (in memory, demo user), so the site runs with zero dependencies.
var pgConnection = builder.Configuration.GetConnectionString("Default");
var usePostgres = !string.IsNullOrWhiteSpace(pgConnection);

if (usePostgres)
{
    builder.Services.AddSharedPostgres(pgConnection!);                       // shared.*, platform.*, 4 orbit.* tables
    builder.Services.AddDbContext<OrbitDbContext>(o => o.UseNpgsql(pgConnection).UseSnakeCaseNamingConvention());   // the other 5 orbit.* tables + read_snapshots
    builder.Services.AddHostedService<OrbitBootstrapService>();
    builder.Services.AddSingleton<IOrbitReadModel, PostgresOrbitReadModel>();
    builder.Services.AddScoped<IOrbitStateStore, PostgresOrbitStateStore>();
    builder.Services.AddScoped<IOutboundSyncDispatcher, PostgresOutboundSyncDispatcher>();
    builder.Services.AddScoped<IConnectorDataQueryService, PostgresConnectorDataQueryService>();
    builder.Services.AddScoped<IOrbitServiceNowGateway, PostgresOrbitServiceNowGateway>();
    builder.Services.AddAuthentication(SignedCookieAuthHandler.SchemeName)
        .AddScheme<AuthenticationSchemeOptions, SignedCookieAuthHandler>(SignedCookieAuthHandler.SchemeName, _ => { });
}
else
{
    builder.Services.AddSingleton<IOrbitReadModel, DemoReadModel>();
    builder.Services.AddSingleton<IOrbitStateStore, InMemoryOrbitStateStore>();
    builder.Services.AddScoped<IOutboundSyncDispatcher, NoOpOutboundSyncDispatcher>();
    builder.Services.AddScoped<IConnectorDataQueryService, DemoConnectorDataQueryService>();
    builder.Services.AddScoped<IOrbitServiceNowGateway, DemoOrbitServiceNowGateway>();
    builder.Services.AddAuthentication(DemoAuthHandler.SchemeName)
        .AddScheme<AuthenticationSchemeOptions, DemoAuthHandler>(DemoAuthHandler.SchemeName, _ => { });
}

builder.Services.AddAuthorization(OrbitPolicies.Configure);

var app = builder.Build();

app.Logger.LogInformation("ORBIT API starting in {Mode} mode.", usePostgres ? "PostgreSQL" : "local demo");

app.UseResponseCompression();

// Same guard as the PowerShell build: a POST must carry X-Dashboard: 1, which a form on another site can't add.
app.Use(async (ctx, next) =>
{
    if (HttpMethods.IsPost(ctx.Request.Method) && ctx.Request.Path.StartsWithSegments("/api") && ctx.Request.Headers["X-Dashboard"] != "1")
    {
        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        await ctx.Response.WriteAsJsonAsync(new { error = "Forbidden" });
        return;
    }
    await next();
});

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();

/// <summary>Visible to the test project (WebApplicationFactory).</summary>
public partial class Program;
