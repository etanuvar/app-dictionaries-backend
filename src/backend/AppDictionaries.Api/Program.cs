using System.Threading.RateLimiting;
using AppDictionaries.Api.Controllers;
using AppDictionaries.Api.GraphQL;
using AppDictionaries.Api.Security;
using AppDictionaries.Application;
using AppDictionaries.Application.Abstractions;
using AppDictionaries.Infrastructure;
using AppDictionaries.Infrastructure.Persistence;
using Hangfire;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddApplication()
    .AddInfrastructure(builder.Configuration)
    .AddApiSecurity(builder.Configuration);

builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(RateLimitPolicies.Service, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.User.FindFirst("sub")?.Value ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 600, Window = TimeSpan.FromMinutes(1) }));
});

builder.Services
    .AddGraphQLServer()
    .AddAuthorization()
    .AddQueryType<Query>()
    .AddMutationType<Mutation>();

var app = builder.Build();

// Database:Provider = SqlServer | InMemory (bez MS SQL, opcjonalnie z danymi demo).
await app.Services.InitializeDatabaseAsync();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseExceptionHandler();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();
app.MapGraphQL();
app.MapHealthChecks("/health");

if (app.Configuration.GetValue<bool>("Hangfire:DashboardEnabled"))
{
    // Domyślny filtr Hangfire wpuszcza wyłącznie żądania z localhost.
    app.UseHangfireDashboard("/hangfire");
}

await app.RunAsync();

/// <summary>Punkt wejścia – publiczny dla WebApplicationFactory w testach integracyjnych.</summary>
public partial class Program;
