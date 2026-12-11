using GOpsHub.Application.Common.Interfaces;
using GOpsHub.Domain.Interfaces;
using GOpsHub.Infrastructure.AI;
using GOpsHub.Infrastructure.Alerting;
using GOpsHub.Infrastructure.GoogleApis;
using GOpsHub.Infrastructure.Persistence;
using GOpsHub.Infrastructure.Persistence.Repositories;
using GOpsHub.Infrastructure.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Hangfire;
using Hangfire.Mongo;
using Hangfire.Mongo.Migration.Strategies;
using Hangfire.Mongo.Migration.Strategies.Backup;

namespace GOpsHub.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructureServices(this IServiceCollection services, IConfiguration configuration)
    {
        // MongoDB Options
        services.Configure<MongoDbSettings>(options =>
        {
            options.ConnectionString = configuration["MONGODB_CONNECTION_STRING"]
                ?? configuration.GetConnectionString("DefaultConnection")
                ?? configuration["MongoDB:ConnectionString"];

            options.DatabaseName = configuration["MONGODB_DATABASE_NAME"]
                ?? configuration["MongoDB:DatabaseName"];
        });

        // MongoDbContext
        services.AddSingleton<MongoDbContext>();

        // Repositories
        services.AddScoped(typeof(IRepository<>), typeof(MongoRepository<>));
        services.AddScoped<ICleanupReviewStore, MongoCleanupReviewStore>();
        services.AddScoped<ICleanupRuleApprovalStore, MongoCleanupRuleApprovalStore>();

        // Security Services
        services.AddScoped<IGoogleAuthService, GoogleAuthService>();
        services.AddScoped<IJwtService, JwtService>();
        services.AddScoped<ITokenEncryptionService, TokenEncryptionService>();
        services.AddScoped<IGoogleTokenService, GoogleTokenService>();

        // Google, AI & Alerting Services
        services.AddScoped<IAdminGoogleCredentialProvider, AdminGoogleCredentialProvider>();
        services.AddScoped<IGoogleConnectionMonitor, GoogleConnectionMonitor>();
        services.AddScoped<IGmailService, GmailApiService>();
        services.AddScoped<ICalendarService, CalendarApiService>();
        services.AddScoped<ISheetsService, SheetsApiService>();
        services.AddScoped<IDriveService, DriveApiService>();
        services.AddScoped<ITasksService, TasksApiService>();
        services.AddSingleton<GeminiRateLimiter>();
        services.AddScoped<IAiUsageTracker, AiUsageTracker>();
        services.AddScoped<IAIService, GeminiAIService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddHostedService<TelegramBotPollingService>();
        services.AddScoped<GOpsHub.Application.Features.DriveGuard.DriveGuardBackgroundJob>();
        services.AddScoped<GOpsHub.Application.Features.EmailOps.EmailCleanupBackgroundJob>();
        services.AddScoped<GOpsHub.Application.Features.Finance.BankTelemetryBackgroundJob>();
        services.AddScoped<GOpsHub.Application.Features.Scheduling.CalendarScheduleBackgroundJob>();
        services.AddScoped<GOpsHub.Application.Features.Notifications.DailyDigestJob>();
        services.AddScoped<GOpsHub.Application.Features.Notifications.GoogleTokenHealthJob>();
        services.AddScoped<GOpsHub.Application.Features.Notifications.DbMaintenanceBackgroundJob>();

        // Hangfire Setup
        var mongoConnString = configuration["MONGODB_CONNECTION_STRING"]
            ?? configuration.GetConnectionString("DefaultConnection")
            ?? configuration["MongoDB:ConnectionString"];

        services.AddHangfire(config =>
        {
            config.SetDataCompatibilityLevel(CompatibilityLevel.Version_180);
            config.UseSimpleAssemblyNameTypeSerializer();
            config.UseRecommendedSerializerSettings();
            
            var migrationOptions = new MongoMigrationOptions
            {
                MigrationStrategy = new MigrateMongoMigrationStrategy(),
                BackupStrategy = new CollectionMongoBackupStrategy()
            };

            config.UseMongoStorage(mongoConnString, "gopshub_hangfire", new MongoStorageOptions
            {
                MigrationOptions = migrationOptions,
                Prefix = "hangfire",
                CheckConnection = false
            });
        });
        
        services.AddHangfireServer();

        return services;
    }
}
