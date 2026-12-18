using System.Text;
using GOpsHub.Infrastructure.Alerting;
using GOpsHub.API.Middleware;
using GOpsHub.Application;
using GOpsHub.Infrastructure;
using Hangfire;
using Hangfire.Dashboard;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

// 0. Load .env file automatically
LoadDotEnvFile();

var builder = WebApplication.CreateBuilder(args);

// Ensure Environment Variables from .env are included in IConfiguration
builder.Configuration.AddEnvironmentVariables();

// 1. Add Layers
builder.Services.AddApplicationServices();
builder.Services.AddInfrastructureServices(builder.Configuration);

// 2. Controllers & SignalR
builder.Services.AddControllers();
builder.Services.AddSignalR(options =>
{
    options.KeepAliveInterval = TimeSpan.FromSeconds(15);
    options.ClientTimeoutInterval = TimeSpan.FromSeconds(60);
});

// 3. JWT Authentication
var jwtSecret = builder.Configuration["JWT_SECRET"] ?? builder.Configuration["Jwt:Secret"]
    ?? throw new InvalidOperationException(
        "JWT_SECRET is not configured. Ensure the .env file exists in the publish output or set the environment variable on the server.");

var jwtIssuer = builder.Configuration["JWT_ISSUER"] ?? builder.Configuration["Jwt:Issuer"] ?? "gopshub";

var jwtAudience = builder.Configuration["JWT_AUDIENCE"] ?? builder.Configuration["Jwt:Audience"] ?? "gopshub-client";

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.RequireHttpsMetadata = false;
    options.SaveToken = true;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = jwtIssuer,
        ValidAudience = jwtAudience,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret))
    };
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            var accessToken = context.Request.Query["access_token"];
            var path = context.HttpContext.Request.Path;
            if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs"))
            {
                context.Token = accessToken;
            }
            return Task.CompletedTask;
        }
    };
});

builder.Services.AddAuthorization();

// 4. CORS
var allowedOrigins = new List<string>
{
    "http://localhost:5173",
    "http://localhost:5000",
    "https://localhost:5173",
    "https://localhost:5000",
    "https://gwpa.thienhn.io.vn",
    "http://gwpa.thienhn.io.vn"
};

var configFrontendUrl = builder.Configuration["FRONTEND_URL"];
if (!string.IsNullOrWhiteSpace(configFrontendUrl))
{
    foreach (var url in configFrontendUrl.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
        if (!allowedOrigins.Contains(url))
        {
            allowedOrigins.Add(url);
        }
    }
}

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.WithOrigins(allowedOrigins.ToArray())
            .SetIsOriginAllowed(origin =>
            {
                if (string.IsNullOrWhiteSpace(origin)) return false;
                if (Uri.TryCreate(origin, UriKind.Absolute, out var uri))
                {
                    return uri.Host == "localhost" || uri.Host.EndsWith("thienhn.io.vn", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith("runasp.net", StringComparison.OrdinalIgnoreCase);
                }
                return false;
            })
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

// 5. Swagger / OpenAPI
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "G-Ops Hub API", Version = "v1" });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Description = "JWT Authorization header using the Bearer scheme. Example: \"Bearer {token}\"",
        Name = "Authorization",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.ApiKey,
        Scheme = "Bearer"
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});

var app = builder.Build();

// Configure Middleware Pipeline
app.UseMiddleware<ExceptionHandlingMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c => c.SwaggerEndpoint("/swagger/v1/swagger.json", "G-Ops Hub API v1"));
}

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

app.UseHangfireDashboard("/hangfire", new DashboardOptions
{
    Authorization = new[] { new HangfireAuthorizationFilter() }
});

using (var scope = app.Services.CreateScope())
{
    try
    {
        var recurringJobManager = scope.ServiceProvider.GetRequiredService<IRecurringJobManager>();
        var configRepo = scope.ServiceProvider.GetRequiredService<GOpsHub.Domain.Interfaces.IRepository<GOpsHub.Domain.Entities.AppConfiguration>>();
        
        var config = configRepo.FindOneAsync(c => c.Key == "DriveGuardIntervalMinutes", CancellationToken.None).GetAwaiter().GetResult()
            ?? configRepo.FindOneAsync(c => c.Key == "DriveGuardInterval", CancellationToken.None).GetAwaiter().GetResult();
        var driveInterval = config != null && int.TryParse(config.Value, out int min) ? min : 120;

        var bankConfig = configRepo.FindOneAsync(c => c.Key == "BankTelemetryIntervalMinutes", CancellationToken.None).GetAwaiter().GetResult();
        var bankInterval = bankConfig != null && int.TryParse(bankConfig.Value, out int bMin) ? bMin : 120;

        var emailConfig = configRepo.FindOneAsync(c => c.Key == "EmailCleanupIntervalHours", CancellationToken.None).GetAwaiter().GetResult();
        var emailInterval = emailConfig != null && int.TryParse(emailConfig.Value, out int eHr) ? eHr : 2;

        var calConfig = configRepo.FindOneAsync(c => c.Key == "CalendarExtractorIntervalHours", CancellationToken.None).GetAwaiter().GetResult();
        var calInterval = calConfig != null && int.TryParse(calConfig.Value, out int cHr) ? cHr : 2;

        var driveCron = GOpsHub.Application.Common.CronScheduleHelper.FromMinutes(driveInterval, defaultMinutes: 120);
        var bankCron = GOpsHub.Application.Common.CronScheduleHelper.FromMinutes(bankInterval, defaultMinutes: 120);
        var emailCron = GOpsHub.Application.Common.CronScheduleHelper.FromHours(emailInterval, defaultHours: 2);
        var calCron = GOpsHub.Application.Common.CronScheduleHelper.FromHours(calInterval, defaultHours: 2);

        // 1. Drive Guard Audit Job (UC05 & UC06 - Default: Every 2 hours)
        SafeAddOrUpdateJob<GOpsHub.Application.Features.DriveGuard.DriveGuardBackgroundJob>(
            recurringJobManager, "drive-guard-audit", job => job.RunAuditAsync(CancellationToken.None), driveCron, "0 */2 * * *");

        // 2. Automated Inbox Zero Cleanup Job (UC01 - Default: Every 2 hours)
        SafeAddOrUpdateJob<GOpsHub.Application.Features.EmailOps.EmailCleanupBackgroundJob>(
            recurringJobManager, "email-cleanup", job => job.RunAutoCleanupAsync(CancellationToken.None), emailCron, "0 */2 * * *");

        // 3. Automated Bank Telemetry & Sheets Sync Job (UC04 - Default: Every 2 hours)
        SafeAddOrUpdateJob<GOpsHub.Application.Features.Finance.BankTelemetryBackgroundJob>(
            recurringJobManager, "bank-telemetry", job => job.RunTelemetryAsync(CancellationToken.None), bankCron, "0 */2 * * *");

        // 4. Smart Calendar Schedule Extractor Job (UC03 - Default: Every 2 hours)
        SafeAddOrUpdateJob<GOpsHub.Application.Features.Scheduling.CalendarScheduleBackgroundJob>(
            recurringJobManager, "calendar-extractor", job => job.RunScheduleExtractionAsync(CancellationToken.None), calCron, "0 */2 * * *");

        // 5. Evening digest (Vietnam time, configurable in Settings > Alerts)
        var digestEnabledConf = configRepo.FindOneAsync(c => c.Key == "DailyDigestEnabled", CancellationToken.None).GetAwaiter().GetResult();
        var digestTimeConf = configRepo.FindOneAsync(c => c.Key == "DailyDigestTime", CancellationToken.None).GetAwaiter().GetResult();
        var digestEnabled = !(digestEnabledConf != null && bool.TryParse(digestEnabledConf.Value, out var dEn) && !dEn);
        if (digestEnabled)
        {
            recurringJobManager.AddOrUpdate<GOpsHub.Application.Features.Notifications.DailyDigestJob>(
                "daily-digest", job => job.RunAsync(CancellationToken.None),
                GOpsHub.Application.Common.VietnamTime.DailyCron(digestTimeConf?.Value),
                new RecurringJobOptions { TimeZone = GOpsHub.Application.Common.VietnamTime.TimeZone });
        }
        else
        {
            recurringJobManager.RemoveIfExists("daily-digest");
        }

        // 6. Daily Google refresh-token probe at 08:00 Vietnam time (alerts only when broken)
        recurringJobManager.AddOrUpdate<GOpsHub.Application.Features.Notifications.GoogleTokenHealthJob>(
            "google-token-health", job => job.RunAsync(CancellationToken.None),
            "0 8 * * *",
            new RecurringJobOptions { TimeZone = GOpsHub.Application.Common.VietnamTime.TimeZone });

        // 7. Weekly DB maintenance at 03:00 Vietnam time every Sunday (prunes resolved >30d records)
        recurringJobManager.AddOrUpdate<GOpsHub.Application.Features.Notifications.DbMaintenanceBackgroundJob>(
            "db-maintenance", job => job.RunAsync(CancellationToken.None),
            "0 3 * * 0",
            new RecurringJobOptions { TimeZone = GOpsHub.Application.Common.VietnamTime.TimeZone });
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[HangfireStartup] Non-fatal error configuring recurring jobs: {ex.Message}");
    }
}

app.MapControllers();
app.MapHub<GOpsHub.Infrastructure.Alerting.NotificationHub>("/hubs/notifications")
    .RequireAuthorization(new Microsoft.AspNetCore.Authorization.AuthorizeAttribute { Roles = "Admin" });

app.Run();

// Helper method to load .env file from solution or project directories
static void LoadDotEnvFile()
{
    var currentDir = Directory.GetCurrentDirectory();
    var possibleEnvPaths = new[]
    {
        Path.Combine(currentDir, ".env"),
        Path.Combine(currentDir, "..", ".env"),
        Path.Combine(currentDir, "..", "..", ".env")
    };

    foreach (var path in possibleEnvPaths)
    {
        if (File.Exists(path))
        {
            Console.WriteLine($"[LoadDotEnvFile] Loaded .env from: {Path.GetFullPath(path)}");
            foreach (var line in File.ReadAllLines(path))
            {
                var trimmed = line.Trim();
                if (string.IsNullOrWhiteSpace(trimmed) || trimmed.StartsWith("#")) continue;

                var parts = trimmed.Split('=', 2);
                if (parts.Length == 2)
                {
                    var key = parts[0].Trim();
                    var value = parts[1].Trim().Trim('"', '\'');
                    Environment.SetEnvironmentVariable(key, value);
                }
            }
            return;
        }
    }

    Console.WriteLine($"[LoadDotEnvFile] WARNING: No .env file found. Searched: {string.Join(", ", possibleEnvPaths.Select(Path.GetFullPath))}");
}

static void SafeAddOrUpdateJob<T>(IRecurringJobManager manager, string jobId, System.Linq.Expressions.Expression<Func<T, Task>> methodCall, string cronExpression, string fallbackCron)
{
    try
    {
        manager.AddOrUpdate<T>(jobId, methodCall, cronExpression);
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[HangfireStartup] Warning: Failed to register job '{jobId}' with cron '{cronExpression}': {ex.Message}. Falling back to '{fallbackCron}'.");
        try
        {
            manager.AddOrUpdate<T>(jobId, methodCall, fallbackCron);
        }
        catch (Exception fallbackEx)
        {
            Console.WriteLine($"[HangfireStartup] Error: Fallback registration also failed for job '{jobId}': {fallbackEx.Message}");
        }
    }
}

public class HangfireAuthorizationFilter : Hangfire.Dashboard.IDashboardAuthorizationFilter
{
    public bool Authorize(Hangfire.Dashboard.DashboardContext context)
    {
        var httpContext = context.GetHttpContext();
        if (httpContext == null) return false;

        // Allow loopback / localhost in development
        var connection = httpContext.Connection;
        if (connection.RemoteIpAddress != null && System.Net.IPAddress.IsLoopback(connection.RemoteIpAddress))
        {
            return true;
        }

        // Allow authenticated admin users
        return httpContext.User.Identity?.IsAuthenticated == true &&
               (httpContext.User.IsInRole("Admin") || httpContext.User.HasClaim(System.Security.Claims.ClaimTypes.Role, "Admin"));
    }
}

