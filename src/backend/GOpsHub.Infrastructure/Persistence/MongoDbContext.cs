using GOpsHub.Domain.Entities;
using Microsoft.Extensions.Options;
using MongoDB.Driver;

namespace GOpsHub.Infrastructure.Persistence;

public class MongoDbContext
{
    private readonly IMongoDatabase _database;

    public MongoDbContext(IOptions<MongoDbSettings> settings)
    {
        if (string.IsNullOrEmpty(settings.Value.ConnectionString))
            throw new InvalidOperationException(
                "MongoDB ConnectionString is not configured. Ensure MONGODB_CONNECTION_STRING is set in .env or environment variables.");

        var client = new MongoClient(settings.Value.ConnectionString);
        _database = client.GetDatabase(settings.Value.DatabaseName);
        EnsureCleanupIndexes();
    }

    private void EnsureCleanupIndexes()
    {
        var reviews = GetCollection<CleanupReview>();
        reviews.Indexes.CreateOne(new CreateIndexModel<CleanupReview>(
            Builders<CleanupReview>.IndexKeys.Ascending(x => x.EmailId),
            new CreateIndexOptions { Unique = true, Name = "ux_cleanup_review_email_id" }));

        var feedback = GetCollection<CleanupFeedback>();
        feedback.Indexes.CreateOne(new CreateIndexModel<CleanupFeedback>(
            Builders<CleanupFeedback>.IndexKeys.Ascending(x => x.ReviewId),
            new CreateIndexOptions<CleanupFeedback>
            {
                Unique = true,
                Name = "ux_cleanup_feedback_review_id",
                PartialFilterExpression = new JsonFilterDefinition<CleanupFeedback>("{ reviewId: { $type: 'string' } }")
            }));

        // Free-tier MongoDB M0 indexes: 30-day TTL on operational logs (keeps 512MB quota healthy)
        // plus query/sort indexes on transactions, alerts, schedules, and configuration.
        var logRetention = TimeSpan.FromDays(30);

        GetCollection<AppConfiguration>().Indexes.CreateOne(new CreateIndexModel<AppConfiguration>(
            Builders<AppConfiguration>.IndexKeys.Ascending(x => x.Key),
            new CreateIndexOptions { Name = "ix_appconfig_key" }));

        EnsureTtlIndex(GetCollection<CleanupLog>(),
            Builders<CleanupLog>.IndexKeys.Descending(x => x.ExecutedAt),
            "ix_cleanuplog_executed_at",
            logRetention);

        EnsureTtlIndex(GetCollection<EmailActionLog>(),
            Builders<EmailActionLog>.IndexKeys.Descending(x => x.ExecutedAt),
            "ix_emailactionlog_executed_at",
            logRetention);

        GetCollection<Transaction>().Indexes.CreateMany(new[]
        {
            new CreateIndexModel<Transaction>(
                Builders<Transaction>.IndexKeys.Descending(x => x.TransactionDate),
                new CreateIndexOptions { Name = "ix_transaction_date" }),
            new CreateIndexModel<Transaction>(
                Builders<Transaction>.IndexKeys.Ascending(x => x.SourceEmailId),
                new CreateIndexOptions { Name = "ix_transaction_source_email_id" })
        });

        EnsureTtlIndex(GetCollection<DriveAuditLog>(),
            Builders<DriveAuditLog>.IndexKeys.Descending(x => x.ActionTimestamp),
            "ix_driveauditlog_timestamp",
            logRetention);

        GetCollection<SecurityAlert>().Indexes.CreateOne(new CreateIndexModel<SecurityAlert>(
            Builders<SecurityAlert>.IndexKeys.Ascending(x => x.IsResolved).Descending(x => x.CreatedAt),
            new CreateIndexOptions { Name = "ix_securityalert_resolved_created" }));

        GetCollection<ExtractedSchedule>().Indexes.CreateOne(new CreateIndexModel<ExtractedSchedule>(
            Builders<ExtractedSchedule>.IndexKeys.Ascending(x => x.SourceEmailId),
            new CreateIndexOptions { Name = "ix_extractedschedule_email_id" }));
    }

    private static void EnsureTtlIndex<T>(
        IMongoCollection<T> collection,
        IndexKeysDefinition<T> keys,
        string indexName,
        TimeSpan expireAfter)
    {
        var model = new CreateIndexModel<T>(keys, new CreateIndexOptions
        {
            Name = indexName,
            ExpireAfter = expireAfter
        });

        try
        {
            collection.Indexes.CreateOne(model);
        }
        catch (MongoCommandException ex) when (ex.Code == 85 || ex.CodeName == "IndexOptionsConflict")
        {
            // An earlier non-TTL index with the same name exists; drop and recreate with TTL.
            collection.Indexes.DropOne(indexName);
            collection.Indexes.CreateOne(model);
        }
    }

    public IMongoCollection<T> GetCollection<T>(string? name = null)
    {
        var collectionName = name ?? GetDefaultCollectionName<T>();
        return _database.GetCollection<T>(collectionName);
    }

    private static string GetDefaultCollectionName<T>()
    {
        var typeName = typeof(T).Name;
        return typeName switch
        {
            nameof(AdminUser) => "admin_user",
            nameof(CleanupRule) => "cleanup_rules",
            nameof(CleanupLog) => "cleanup_logs",
            nameof(AIDraft) => "ai_drafts",
            nameof(ReplyTemplate) => "reply_templates",
            nameof(ExtractedSchedule) => "extracted_schedules",
            nameof(Transaction) => "transactions",
            nameof(MonitoredFolder) => "monitored_folders",
            nameof(DriveAuditLog) => "drive_audit_logs",
            nameof(SecurityAlert) => "security_alerts",
            nameof(Notification) => "notifications",
            nameof(BackupRecord) => "backup_records",
            nameof(EmailActionLog) => "email_action_logs",
            nameof(CleanupFeedback) => "cleanup_feedbacks",
            nameof(CleanupReview) => "cleanup_reviews",
            nameof(AppConfiguration) => "appconfigurations",
            _ => typeName.ToLowerInvariant() + "s"
        };
    }
}
