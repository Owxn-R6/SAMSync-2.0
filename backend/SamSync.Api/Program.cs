using Microsoft.Extensions.Http.Resilience;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication;
using SamSync.Api.Auth;
using SamSync.Api.Data;
using SamSync.Api.Services;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Messaging;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddSingleton<InMemoryStore>();
builder.Services.AddDocumentGenerator(builder.Configuration);
builder.Services.AddHttpClient(NotifyEngineClient.HttpClientName, client =>
{
    client.Timeout = Timeout.InfiniteTimeSpan;
}).AddStandardResilienceHandler(o =>
{
    o.Retry.DisableForUnsafeHttpMethods(); // a repeated POST could notify people twice
    o.AttemptTimeout.Timeout = TimeSpan.FromSeconds(15); // a scaled-to-zero engine is slow to wake
});
builder.Services.AddHttpClient(NotifyEngineClient.SseHttpClientName, client => client.Timeout = Timeout.InfiniteTimeSpan);
builder.Services.AddHttpClient("customer-email", client => client.Timeout = Timeout.InfiniteTimeSpan);
builder.Services.AddSingleton<NotifyEngineClient>();
builder.Services.AddSingleton<ApiClientAuthService>();
builder.Services.AddScoped<MonitorUpdates>(sp => new MonitorUpdates(sp));
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton(new ListCache(TimeProvider.System));
builder.Services.AddScoped<CachedLists>();
builder.Services.AddSingleton<ImpersonationAuditInterceptor>();
// Applies to SamSyncDbContext however it is registered (pooled Postgres here, or a test's own registration).
builder.Services.ConfigureDbContext<SamSyncDbContext>((sp, options) =>
    options.AddInterceptors(sp.GetRequiredService<ImpersonationAuditInterceptor>()));

var pgConnection = builder.Configuration.GetConnectionString("Default");
var usePostgres = !string.IsNullOrWhiteSpace(pgConnection);
// Without a database, sign-in is only the local stand-in, so never start that way outside a developer's machine.
// Azure Container Apps sets CONTAINER_APP_NAME; the dev environment there also runs as Development.
if (!usePostgres && (!builder.Environment.IsDevelopment() || !string.IsNullOrEmpty(builder.Configuration["CONTAINER_APP_NAME"])))
    throw new InvalidOperationException("ConnectionStrings:Default must be set. Running without a database is only allowed in local Development.");

var corsOrigins = CorsOrigins.From(builder.Configuration, "http://localhost:5173");

builder.Services.AddCors(options =>
{
    options.AddPolicy("LocalFrontend", policy =>
        policy.WithOrigins(corsOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials());
});

if (usePostgres)
{
    // Issue #140: customer data follows the admin console's live/demo switch; sign-in always uses live.
    builder.Services.AddSharedPostgresWithDemoMode(pgConnection!, builder.Configuration.GetConnectionString("Demo"),
        (sp, options) => options.AddInterceptors(sp.GetRequiredService<ImpersonationAuditInterceptor>()));
    builder.Services.AddScoped<IMessageBus, NotifyingOutboxMessageBus>();
    builder.Services.AddScoped<IOutboundSyncDispatcher, PostgresOutboundSyncDispatcher>();
    builder.Services.AddScoped<ISamSyncRepository, PostgresSamSyncRepository>();
    builder.Services.AddScoped<IVendorReleaseStore, PostgresVendorReleaseStore>();
    builder.Services.AddScoped<ICalendarService, PostgresCalendarService>();
    builder.Services.AddHostedService<CredentialBootstrapService>();
    builder.Services.AddSingleton<IJobLock>(new PostgresJobLock(pgConnection!));
    builder.Services.AddHostedService<CalendarPlanningService>();
    builder.Services.AddAuthentication(SignedCookieAuthHandler.SchemeName)
        .AddScheme<AuthenticationSchemeOptions, SignedCookieAuthHandler>(SignedCookieAuthHandler.SchemeName, _ => { });
}
else
{
    builder.Services.ForwardPlatformDbContext(); // tests give this app a context without a connection string
    builder.Services.AddScoped<IOutboundSyncDispatcher, NoOpOutboundSyncDispatcher>();
    builder.Services.AddScoped<ISamSyncRepository, InMemorySamSyncRepository>();
    builder.Services.AddScoped<IVendorReleaseStore, InMemoryVendorReleaseStore>();
    builder.Services.AddSingleton<ICalendarService, InMemoryCalendarService>();
    builder.Services.AddAuthentication(DevAuthHandler.SchemeName)
        .AddScheme<AuthenticationSchemeOptions, DevAuthHandler>(DevAuthHandler.SchemeName, _ => { });
}

builder.Services.AddAuthorization(AuthorizationPolicies.Configure);

builder.Services.AddAuthRateLimits(ApiClientRateLimits.Add);

var app = builder.Build();

// Without a shared key each process would sign API tokens with its own random one and sign-in cookies could not be issued,
// so only a developer's PC may start without it. Deployed dev environments also run as Development, hence CONTAINER_APP_NAME.
if ((!app.Environment.IsDevelopment() || !string.IsNullOrWhiteSpace(app.Configuration["CONTAINER_APP_NAME"])) &&
    (app.Configuration["AUTH_SIGNING_KEY"]?.Length ?? 0) < 32)
{
    throw new InvalidOperationException("AUTH_SIGNING_KEY must be set and at least 32 characters.");
}
// Issue #29: an unhandled error answers with RFC 7807 ProblemDetails, never the exception text
app.UseExceptionHandler();
// Issue #38: the Container Apps probes answer before anything that could need the database or a sign-in
app.UseHealthProbes();

var enableSwagger = app.Environment.IsDevelopment() &&
    string.Equals(builder.Configuration["ENABLE_SWAGGER"], "true", StringComparison.OrdinalIgnoreCase);
if (enableSwagger)
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseResponseCompression();
app.UseCors("LocalFrontend");
app.UseMiddleware<CsrfHeaderMiddleware>((Func<HttpRequest, bool>)ApiClientAuthService.HasApiCredentials);
app.UseRateLimiter(); // before authentication: API client secrets are checked there, and that check is slow
app.UseAuthentication();
app.UseMiddleware<DataModeMiddleware>();
app.UseMiddleware<MustChangePasswordMiddleware>();
app.UseAuthorization();
// Issue #181: a write through this replica clears its list cache for that data mode as soon as it's done.
// Not for a server monitor's heartbeat: no cached list reads server data, and monitors report every few minutes
app.Use(async (context, next) =>
{
    try
    {
        await next(context);
    }
    finally
    {
        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method) && !HttpMethods.IsOptions(context.Request.Method)
            && !context.Request.Path.Equals("/api/servers/heartbeat", StringComparison.OrdinalIgnoreCase))
            context.RequestServices.GetRequiredService<ListCache>().Clear(ListCache.ModeOf(context.RequestServices));
    }
});
app.UseRevalidation();
app.MapControllers();

app.Run();

/// <summary>Visible to the test project (WebApplicationFactory).</summary>
public partial class Program;
