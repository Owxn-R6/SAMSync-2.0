using Microsoft.AspNetCore.Authentication;
using SamSync.Api.Auth;
using SamSync.Api.Data;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Messaging;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddSingleton<InMemoryStore>();

var pgConnection = builder.Configuration.GetConnectionString("Default");
var usePostgres = !string.IsNullOrWhiteSpace(pgConnection);

var corsOrigins = (builder.Configuration["CORS_ORIGINS"] ?? "http://localhost:5173")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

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
    builder.Services.AddSharedPostgres(pgConnection!);
    builder.Services.AddScoped<IMessageBus, PostgresOutboxMessageBus>();
    builder.Services.AddScoped<ISamSyncRepository, PostgresSamSyncRepository>();
    builder.Services.AddHostedService<CredentialBootstrapService>();
    builder.Services.AddAuthentication(SignedCookieAuthHandler.SchemeName)
        .AddScheme<AuthenticationSchemeOptions, SignedCookieAuthHandler>(SignedCookieAuthHandler.SchemeName, _ => { });
}
else
{
    builder.Services.AddScoped<ISamSyncRepository, InMemorySamSyncRepository>();
    builder.Services.AddAuthentication(DevAuthHandler.SchemeName)
        .AddScheme<AuthenticationSchemeOptions, DevAuthHandler>(DevAuthHandler.SchemeName, _ => { });
}

builder.Services.AddAuthorization(AuthorizationPolicies.Configure);

var app = builder.Build();

var enableSwagger = app.Environment.IsDevelopment() &&
    string.Equals(builder.Configuration["ENABLE_SWAGGER"], "true", StringComparison.OrdinalIgnoreCase);
if (enableSwagger)
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors("LocalFrontend");
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();
