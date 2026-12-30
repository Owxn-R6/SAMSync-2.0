using Microsoft.Extensions.Http.Resilience;
using Microsoft.EntityFrameworkCore;
using Admin.Api.Auth;
using Admin.Api.Data;
using Admin.Api.Services;
using Microsoft.AspNetCore.Authentication;
using SamSyncOrbit.Connectors;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(o => o.AddServerHeader = false);
builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddResponseCompression(o => o.EnableForHttps = true);
builder.Services.AddHttpClient(AdminAutoEngineClient.HttpClientName, client =>
{
    client.Timeout = TimeSpan.FromSeconds(150);
}).AddStandardResilienceHandler(o =>
{
    o.Retry.DisableForUnsafeHttpMethods(); // a repeated POST could run a job twice
    // Connector polls run for minutes; each call sets its own shorter deadline
    o.AttemptTimeout.Timeout = o.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(150);
    o.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(300);
});
builder.Services.AddSingleton<AdminAutoEngineClient>();
// Issue #565: Run now for the scheduled Container Apps jobs. No retries: a repeated start would run a job twice
builder.Services.AddHttpClient(ArmContainerAppJobs.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddSingleton<IContainerAppJobs, ArmContainerAppJobs>();
builder.Services.AddSingleton<AdminInMemoryStore>();
// Issue #755: Service Monitor releases, fetched from their fixed GitHub address only
builder.Services.AddHttpClient(MonitorReleaseSource.HttpClientName, client => client.Timeout = Timeout.InfiniteTimeSpan); // each download has its own limit
builder.Services.AddSingleton(new MonitorSigningKeys(Sync.ServiceMonitor.UpdateKeys.Load()));
builder.Services.AddSingleton<MonitorReleaseSource>();
builder.Services.AddSingleton<Admin.Api.Controllers.InboundCallerLimiter>();
builder.Services.AddConnectorSecretStore(builder.Configuration);
builder.Services.AddDocumentGenerator(builder.Configuration);

var pgConnection = builder.Configuration.GetConnectionString("Default");
var usePostgres = !string.IsNullOrWhiteSpace(pgConnection);
// Without a database, sign-in is only the local stand-in, so never start that way outside a developer's machine.
// Azure Container Apps sets CONTAINER_APP_NAME; the dev environment there also runs as Development.
if (!usePostgres && (!builder.Environment.IsDevelopment() || !string.IsNullOrEmpty(builder.Configuration["CONTAINER_APP_NAME"])))
    throw new InvalidOperationException("ConnectionStrings:Default must be set. Running without a database is only allowed in local Development.");

var corsOrigins = CorsOrigins.From(builder.Configuration, "http://localhost:5175");

builder.Services.AddCors(options =>
{
    options.AddPolicy("LocalAdminFrontend", policy =>
        policy.WithOrigins(corsOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials());
});

if (usePostgres)
{
    builder.Services.AddSamSyncPostgres(pgConnection!);
    // Issue #140: the demo database, only opened to check it and copy staff into it when switching to demo.
    var demoConnection = builder.Configuration.GetConnectionString("Demo");
    if (!string.IsNullOrWhiteSpace(demoConnection))
        builder.Services.AddSingleton(new Admin.Api.Controllers.DemoDatabase(() => new SamSyncDbContext(
            new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(demoConnection).Options)));
    builder.Services.AddHostedService<DocumentStudioSeederHostedService>();
    builder.Services.AddHostedService<DatasetPollRunWorker>();
    builder.Services.AddAuthentication(AdminSignedCookieAuthHandler.SchemeName)
        .AddScheme<AuthenticationSchemeOptions, AdminSignedCookieAuthHandler>(AdminSignedCookieAuthHandler.SchemeName, _ => { });
}
else
{
    builder.Services.ForwardPlatformDbContext(); // tests give this app a context without a connection string
    builder.Services.AddAuthentication(AdminDemoAuthHandler.SchemeName)
        .AddScheme<AuthenticationSchemeOptions, AdminDemoAuthHandler>(AdminDemoAuthHandler.SchemeName, _ => { });
}

builder.Services.AddAuthorization(AdminPolicies.Configure);

builder.Services.AddAuthRateLimits();

var app = builder.Build();

// Fail at startup, not at the first sign-in. KEEP IN STEP with SamSync.Api/Program.cs.
if (usePostgres && (!app.Environment.IsDevelopment() || !string.IsNullOrWhiteSpace(app.Configuration["CONTAINER_APP_NAME"])) &&
    (app.Configuration["AUTH_SIGNING_KEY"]?.Length ?? 0) < 32)
{
    throw new InvalidOperationException("AUTH_SIGNING_KEY must be set and at least 32 characters.");
}
// Issue #29: an unhandled error answers with RFC 7807 ProblemDetails, never the exception text
app.UseExceptionHandler();
// Issue #38: the Container Apps probes answer before anything that could need the database or a sign-in
app.UseHealthProbes();

app.Logger.LogInformation("Platform Admin Console API starting in {Mode} mode.", usePostgres ? "PostgreSQL" : "local demo");

// Browser security headers for the SPA and the API. The CSP is enforced, so index.html has no inline script. KEEP IN STEP with frontend/security-headers.conf
app.Use((ctx, next) =>
{
    var headers = ctx.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    headers["X-Frame-Options"] = "DENY";
    headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
    headers["Strict-Transport-Security"] = "max-age=31536000";
    headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; font-src 'self' https://fonts.gstatic.com; img-src 'self' data: blob:; connect-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
    return next(ctx);
});

app.UseResponseCompression();
app.UseCors("LocalAdminFrontend");
app.UseDefaultFiles();
// #469: index.html names the current hashed bundles, so browsers must ask each time or they keep showing the old console after a deploy
var spaFiles = new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        if (ctx.File.Name.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
            ctx.Context.Response.Headers.CacheControl = "no-cache, must-revalidate";
    }
};
app.UseStaticFiles(spaFiles);
app.UseMiddleware<CsrfHeaderMiddleware>();
app.UseAuthentication();
app.UseMiddleware<MustChangePasswordMiddleware>();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();

// Guard /api/* from SPA fallback so unknown API routes return 404 JSON rather than index.html
app.Map("/api/{**slug}", () => Results.NotFound(new { error = "API endpoint not found." }));
app.MapFallbackToFile("index.html", spaFiles);

app.Run();

/// <summary>Visible to integration tests (WebApplicationFactory).</summary>
public partial class Program;
