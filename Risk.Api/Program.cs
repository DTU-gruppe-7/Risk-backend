using System.Reflection;
using System.Text.Json.Serialization;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Authorization;
using Npgsql;
using Scalar.AspNetCore;
using Risk.Api.Auth;
using Risk.Api.BackgroundServices;
using Risk.Api.ErrorHandling;
using Risk.Api.Realtime;
using Risk.Application;
using Risk.Application.Interfaces;
using Risk.Infrastructure;
using Risk.Infrastructure.Email;
using Risk.Infrastructure.Identity;
using Risk.Infrastructure.Persistence;
using Microsoft.Extensions.Options;
using Risk.Api.Controllers;
using System.Threading.RateLimiting;
using OpenTelemetry.Metrics;

var builder = WebApplication.CreateBuilder(args);
var isDesignTime = Assembly.GetEntryAssembly() != Assembly.GetExecutingAssembly();

// In production, secrets are mounted as files in /run/secrets (Docker Compose secrets).
// The file name is the key: "Jwt__Key" becomes Jwt:Key. The folder does not exist locally, so it is optional.
builder.Configuration.AddKeyPerFile("/run/secrets", optional: true);

// Local only: the same .env as docker compose, so "dotnet run" and "dotnet ef" need no setup script.
// The file is not in the image (.dockerignore), so in containers nothing happens.
if (builder.Environment.IsDevelopment())
{
    var envFile = Path.Combine(builder.Environment.ContentRootPath, "..", ".env");
    if (File.Exists(envFile))
    {
        var env = new Dictionary<string, string>();
        foreach (var line in File.ReadAllLines(envFile).Select(l => l.Trim()))
        {
            if (line.Length == 0 || line.StartsWith('#') || !line.Contains('=')) continue;
            var parts = line.Split('=', 2);
            env[parts[0].Trim()] = parts[1].Trim().Trim('"', '\'');
        }

        string Require(string key) => env.TryGetValue(key, out var value) && value.Length > 0
            ? value
            : throw new InvalidOperationException($"{key} mangler i {Path.GetFullPath(envFile)}.");

        var connection = new NpgsqlConnectionStringBuilder
        {
            Host = "localhost",
            Port = int.Parse(env.GetValueOrDefault("POSTGRES_PORT", "5433")),
            Database = Require("POSTGRES_DB"),
            Username = "risk_app",
            Password = Require("POSTGRES_APP_PASSWORD"),
        };

        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = connection.ConnectionString,
            ["Jwt:Key"] = Require("JWT_KEY"),
        });
    }
}

// The same JSON rules for the controllers' responses (MVC) and for the OpenAPI document. The generator reads
// the general HTTP settings, not MVC's, so a converter only on MVC gave a document that
// described enums as numbers, although the API sent strings (task 19).
// - Enums as strings: "InProgress" instead of 1.
// - Strict: numbers must be numbers. Without it .NET accepts "5" as 5, and the document describes
//   every integer as "integer or string", so the frontend's types become number | string.
static void ConfigureJson(JsonSerializerOptions options)
{
    options.Converters.Add(new JsonStringEnumConverter());
    options.NumberHandling = JsonNumberHandling.Strict;
}

builder.Services
    .AddControllers()
    .AddJsonOptions(options => ConfigureJson(options.JsonSerializerOptions));
builder.Services.ConfigureHttpJsonOptions(options => ConfigureJson(options.SerializerOptions));

// Multi-line XML comments get the operating system's line endings: \r\n on Windows and \n on Linux.
// Without this, openapi.json depends on who built it, and CI's check of the file fails.
builder.Services.AddOpenApi(options =>
    options.AddDocumentTransformer((document, _, _) =>
    {
        foreach (var path in document.Paths.Values)
            if (path.Operations is not null)
                foreach (var operation in path.Operations.Values)
                {
                    operation.Summary = operation.Summary?.ReplaceLineEndings("\n");
                    operation.Description = operation.Description?.ReplaceLineEndings("\n");
                }
        return Task.CompletedTask;
    }));

builder.Services.AddRealtime();
builder.Services.AddApplication();
// Build tools (OpenAPI generation, dotnet ef) construct the host without running it, and must not start timers.
if (!isDesignTime)
{
    builder.Services.AddHostedService<TurnTimeoutWorker>();
    builder.Services.AddHostedService<GameConclusionWorker>();
    builder.Services.AddHostedService<EmailDispatcher>();
    // Fail at startup instead of at the first mail, e.g. on a missing API key in production.
    builder.Services.AddOptions<EmailOptions>().ValidateOnStart();
}
builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();

// Domain/application exceptions → ProblemDetails (RFC 7807), see ProblemDetailsExceptionHandler.
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ProblemDetailsExceptionHandler>();

// Local development only. In production the frontend and API are served from the same origin via Caddy.
builder.Services.AddCors(options =>
    options.AddPolicy("frontend", policy => policy
        .WithOrigins("http://localhost:5173")
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials()));

// Behind Caddy: only trust X-Forwarded-* from the proxy network (set in compose).
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    var proxyNetwork = builder.Configuration["ReverseProxy:Network"];
    if (!string.IsNullOrWhiteSpace(proxyNetwork))
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(proxyNetwork));
});

// /healthz = the process is running, /readyz = the process can reach the database.
builder.Services.AddHealthChecks()
    .AddDbContextCheck<AppDbContext>("database", tags: ["ready"]);

// Login and registration: at most N attempts per minute per IP. Lockout per account happens in Identity.
// The IP is the client's and not Caddy's, because UseForwardedHeaders runs first.
var authPermitLimit = builder.Configuration.GetValue("RateLimiting:AuthPermitLimit", 10);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(AuthController.RateLimitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = authPermitLimit,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        }
    ));
    options.OnRejected = async (context, _) =>
    {
        var http = context.HttpContext;
        http.RequestServices.GetRequiredService<ILogger<Program>>()
        .LogWarning("Too many auth requests from {RemoteIp} to {Path}.",
        http.Connection.RemoteIpAddress, http.Request.Path);

        await http.RequestServices.GetRequiredService<IProblemDetailsService>()
        .WriteAsync(
            new ProblemDetailsContext
            {
                HttpContext = http,
                ProblemDetails =
                {
                    Status = StatusCodes.Status429TooManyRequests,
                    Title = "Too many requests.",
                    Detail = "Too many attempts. Wait a minute and try again.",
                },
            }
        );
    };
});

// Metrics are sent with OTLP to Prometheus on the server. Locally and in the tests OTEL_EXPORTER_OTLP_ENDPOINT
// is not set, and then nothing is registered. Address, protocol, service name and environment come from the OTEL_* variables.
if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
{
    builder.Services.AddOpenTelemetry().WithMetrics(metrics => metrics
        .AddMeter(
            "Microsoft.AspNetCore.Hosting",          // requests, response times and status codes
            "Microsoft.AspNetCore.Server.Kestrel",   // connections
            "Microsoft.AspNetCore.Http.Connections", // SignalR connections
            "Microsoft.AspNetCore.RateLimiting",     // rejected login and registration attempts
            "System.Runtime",                        // memory, GC and threads
            AuthMetrics.MeterName)                   // login attempts by result
        .AddOtlpExporter());
}

// "dotnet build" (OpenAPI generation), "dotnet ef" and migration bundles all build
// the host without starting it. The tell is that the entry assembly is the tool, not the API itself.
// The same JwtOptions as JwtTokenService uses, so issuing and validation can never drift apart.
var jwt = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();

if (isDesignTime)
{
    if (string.IsNullOrWhiteSpace(jwt.Key))
        jwt.Key = "design-time-placeholder-bruges-aldrig-til-rigtige-tokens";
}
else
{
    // Fail early at startup instead of at the first login.
    jwt.Validate();
}

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = jwt.CreateValidationParameters();
        options.Events = RealtimeEndpoints.ReadTokenFromQueryOnHubs();
    });

// Deny by default: an endpoint without [Authorize] or [AllowAnonymous] requires login.
builder.Services.AddAuthorization(options =>
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build());

var app = builder.Build();

app.UseForwardedHeaders();
app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();                 // the document at /openapi/v1.json
    app.MapScalarApiReference().AllowAnonymous();      // the UI at /scalar/v1
    app.UseCors("frontend");
}

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapHealthChecks("/healthz", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/readyz", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }).AllowAnonymous();
app.MapControllers();
app.MapRealtimeHubs();

app.Run();

// Lets the integration tests start the API with WebApplicationFactory<Program>.
public partial class Program;
