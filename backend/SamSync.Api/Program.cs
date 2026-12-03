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
if (!string.IsNullOrWhiteSpace(pgConnection))
{
    builder.Services.AddSharedPostgres(pgConnection);
    builder.Services.AddScoped<IMessageBus, PostgresOutboxMessageBus>();
    builder.Services.AddScoped<ISamSyncRepository, PostgresSamSyncRepository>();
}
else
{
    builder.Services.AddScoped<ISamSyncRepository, InMemorySamSyncRepository>();
}

var corsOrigins = (builder.Configuration["CORS_ORIGINS"] ?? "http://localhost:5173")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

builder.Services.AddCors(options =>
{
    options.AddPolicy("LocalFrontend", policy =>
        policy.WithOrigins(corsOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod());
});

builder.Services.AddAuthentication(DevAuthHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, DevAuthHandler>(DevAuthHandler.SchemeName, _ => { });

builder.Services.AddAuthorization(AuthorizationPolicies.Configure);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors("LocalFrontend");
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();
