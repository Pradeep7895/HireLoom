using Recruitment.Api.Auth;
using Recruitment.Api.Configuration;
using Recruitment.Api.Services;
using Recruitment.Application;
using Recruitment.Domain.Common;
using Recruitment.Infrastructure;
using Recruitment.Infrastructure.Configuration;
using Recruitment.Infrastructure.Persistence;
using Recruitment.Infrastructure.Persistence.Sqlite;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.OpenApi.Models;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// ----- Azure Key Vault (secret management): pull secrets when a vault URI is configured -----
var keyVaultUri = builder.Configuration[$"{AzureOptions.SectionName}:KeyVault:Uri"];
if (!string.IsNullOrWhiteSpace(keyVaultUri))
{
    try
    {
        builder.Configuration.AddAzureKeyVault(new Uri(keyVaultUri), new Azure.Identity.DefaultAzureCredential());
    }
    catch (Exception ex)
    {
        // Don't let an inaccessible/misconfigured vault block local runs — fall back to
        // appsettings/user-secrets/environment variables instead of crashing at startup.
        Console.WriteLine($"Warning: could not load secrets from Key Vault '{keyVaultUri}': {ex.Message}");
    }
}

// ----- Application + Infrastructure (clean architecture composition root) -----
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

// ----- Application Insights (monitoring & observability) -----
var appInsights = builder.Configuration[$"{AzureOptions.SectionName}:ApplicationInsights:ConnectionString"];
if (!string.IsNullOrWhiteSpace(appInsights))
{
    builder.Services.AddApplicationInsightsTelemetry(o => o.ConnectionString = appInsights);
}

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();

// ----- Authentication & Authorization -----
// Self-issued JWT with a username/password login endpoint gives the API real token auth
// out of the box. Signing key comes from config (Key Vault in prod); a development default
// keeps the API runnable locally with no configuration.
var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
if (!jwtOptions.IsConfigured)
{
    jwtOptions.SigningKey = "dev-only-signing-key-change-me-in-production-0123456789";
}

builder.Services.AddSingleton(jwtOptions);
builder.Services.AddSingleton<JwtTokenService>();

// ----- User account persistence -----
// Cosmos DB is used whenever configured so registration/login/profile data survives restarts,
// redeploys and session expiry. Otherwise SQLite is used when configured (local durable storage),
// falling back to the in-memory store when neither is configured.
var cosmosOptions = builder.Configuration.GetSection($"{AzureOptions.SectionName}:CosmosDb").Get<CosmosDbOptions>() ?? new CosmosDbOptions();
var sqliteOptions = builder.Configuration.GetSection(SqliteOptions.SectionName).Get<SqliteOptions>() ?? new SqliteOptions();
if (cosmosOptions.IsConfigured)
{
    builder.Services.AddSingleton<IUserStore, CosmosUserStore>();
}
else if (sqliteOptions.IsConfigured)
{
    builder.Services.AddSingleton<IUserStore, SqliteUserStore>();
}
else
{
    builder.Services.AddSingleton<IUserStore, InMemoryUserStore>();
}

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new JwtTokenService(jwtOptions).ValidationParameters;
        options.MapInboundClaims = false;
    });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy(RecruitmentPolicies.Recruiters, p => p.RequireRole(RecruitmentRoles.RecruiterRoles))
    .AddPolicy(RecruitmentPolicies.Administrators, p => p.RequireRole(RecruitmentRoles.Administrator))
    .AddPolicy(RecruitmentPolicies.CandidatePortal, p => p.RequireRole(
        RecruitmentRoles.Candidate, RecruitmentRoles.Recruiter, RecruitmentRoles.Administrator))
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

builder.Services.AddControllers()
    .AddJsonOptions(options =>
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "HireLoom API",
        Version = "v1",
        Description = "Backend service layer: resume processing, candidate evaluation, AI orchestration, ranking and audit."
    });

    // Allow pasting a bearer token (from /api/auth/login) into Swagger UI.
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Paste the JWT returned by /api/auth/login."
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
            },
            Array.Empty<string>()
        }
    });
});

builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
    p.AllowAnyHeader().AllowAnyMethod().SetIsOriginAllowed(_ => true).AllowCredentials()));

// ----- Rate Limiting (protect auth & AI endpoints from brute force / quota drain) -----
var authPermitLimit = builder.Configuration.GetValue("RateLimiting:AuthPermitLimit", 10);
var aiPermitLimit = builder.Configuration.GetValue("RateLimiting:AiPermitLimit", 20);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, ct) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
        }
        context.HttpContext.Response.ContentType = "application/json";
        await context.HttpContext.Response.WriteAsJsonAsync(
            new { message = "Too many requests. Please wait a moment and try again." }, ct);
    };

    options.AddPolicy("auth", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown-ip",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = authPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    options.AddPolicy("ai", httpContext =>
    {
        var key = httpContext.User.Identity?.IsAuthenticated == true
            ? $"user:{httpContext.User.FindFirst(RecruitmentClaims.PreferredUsername)?.Value ?? httpContext.User.Identity.Name ?? "auth"}"
            : $"ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown-ip"}";
        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: key,
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = aiPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });
});

var app = builder.Build();

// ----- SQLite initialization: create local database file and schema if configured -----
if (sqliteOptions.IsConfigured)
{
    RecruitmentDbContext.EnsureDataDirectoryExists(sqliteOptions.ConnectionString);
    var dbFactory = app.Services.GetRequiredService<IDbContextFactory<RecruitmentDbContext>>();
    await using var db = await dbFactory.CreateDbContextAsync();
    await RecruitmentDbContext.EnsureSchemaUpgradedAsync(db);
}

// ----- Cosmos DB initialization: ensure the RecruitmentDB database and Users container exist -----
if (cosmosOptions.IsConfigured)
{
    using var cosmosInitScope = app.Services.CreateScope();
    var cosmosDbService = cosmosInitScope.ServiceProvider.GetRequiredService<ICosmosDbService>();
    try
    {
        await cosmosDbService.InitializeAsync();
    }
    catch (Exception ex)
    {
        // Don't block startup on a transient Cosmos DB outage — log and continue; requests will
        // surface the underlying error until connectivity is restored.
        Console.WriteLine($"Warning: could not initialize Cosmos DB: {ex.Message}");
    }
}

// ----- Bootstrap administrator (one-time) -----
// Self-registration only ever grants the Candidate role, and creating Recruiter/
// Administrator accounts via POST /api/auth/staff requires an existing Administrator token —
// so with no seeded demo accounts there is no way to create the very first staff account.
// Set Bootstrap:AdminUsername / Bootstrap:AdminPassword (appsettings, user-secrets, env vars or
// Key Vault — never commit real credentials) to have the app create that first Administrator
// account automatically on startup, but only if an account with that username doesn't already
// exist. Leave either value blank to skip this entirely.
var bootstrapAdminUsername = builder.Configuration["Bootstrap:AdminUsername"];
var bootstrapAdminPassword = builder.Configuration["Bootstrap:AdminPassword"];
if (!string.IsNullOrWhiteSpace(bootstrapAdminUsername) && !string.IsNullOrWhiteSpace(bootstrapAdminPassword))
{
    using var bootstrapScope = app.Services.CreateScope();
    var userStore = bootstrapScope.ServiceProvider.GetRequiredService<IUserStore>();
    try
    {
        var existing = await userStore.FindAsync(bootstrapAdminUsername);
        if (existing is null)
        {
            var displayName = builder.Configuration["Bootstrap:AdminDisplayName"];
            var email = builder.Configuration["Bootstrap:AdminEmail"];
            var (created, _) = await userStore.TryRegisterStaffAsync(
                bootstrapAdminUsername,
                bootstrapAdminPassword,
                string.IsNullOrWhiteSpace(displayName) ? bootstrapAdminUsername : displayName,
                email,
                new[] { RecruitmentRoles.Administrator, RecruitmentRoles.Recruiter });

            Console.WriteLine(created
                ? $"Bootstrap administrator account '{bootstrapAdminUsername}' created. Log in and create further staff accounts via POST /api/auth/staff, then remove the Bootstrap:Admin* settings."
                : $"Warning: could not create bootstrap administrator account '{bootstrapAdminUsername}' (username may already be taken).");
        }
    }
    catch (Exception ex)
    {
        // Don't block startup if the store is temporarily unreachable — log and continue.
        Console.WriteLine($"Warning: bootstrap administrator check/creation failed: {ex.Message}");
    }
}

app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;
        var (statusCode, message) = exception switch
        {
            DomainException ex => (StatusCodes.Status400BadRequest, ex.Message),
            ArgumentException ex => (StatusCodes.Status400BadRequest, ex.Message),
            NotSupportedException ex => (StatusCodes.Status400BadRequest, ex.Message),
            FormatException ex => (StatusCodes.Status400BadRequest, ex.Message),
            KeyNotFoundException ex => (StatusCodes.Status404NotFound, ex.Message),
            _ => (StatusCodes.Status500InternalServerError, "An unexpected error occurred.")
        };

        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new { message });
    });
});

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "healthy" })).AllowAnonymous();

app.Run();

/// <summary>Exposed so the integration test project can spin up the API via WebApplicationFactory.</summary>
public partial class Program;
