using GOpsHub.Application.Common.Interfaces;
using GOpsHub.Domain.Entities;
using GOpsHub.Domain.Enums;
using GOpsHub.Domain.Interfaces;
using Microsoft.Extensions.Logging;

namespace GOpsHub.Application.Features.Notifications;

public record DbMaintenanceResult(
    int DraftsDeleted,
    int ReviewsDeleted,
    int SchedulesDeleted,
    int AlertsDeleted)
{
    public int TotalDeleted => DraftsDeleted + ReviewsDeleted + SchedulesDeleted + AlertsDeleted;
}

/// <summary>
/// Weekly housekeeping for MongoDB Atlas M0 (512MB free tier): removes resolved/processed records
/// older than 30 days while keeping pending work, transactions, cleanup rules, and AI feedback intact.
/// Pure time-series log collections (cleanup_logs, email_action_logs, drive_audit_logs) are pruned
/// automatically by 30-day MongoDB TTL indexes configured in MongoDbContext.
/// </summary>
public class DbMaintenanceBackgroundJob
{
    public const string LastResultConfigKey = "DbMaintenanceLastResult";
    public static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    private readonly IRepository<AIDraft> _drafts;
    private readonly IRepository<CleanupReview> _reviews;
    private readonly IRepository<ExtractedSchedule> _schedules;
    private readonly IRepository<SecurityAlert> _alerts;
    private readonly IRepository<AppConfiguration> _config;
    private readonly INotificationService _notifications;
    private readonly ILogger<DbMaintenanceBackgroundJob> _logger;

    public DbMaintenanceBackgroundJob(
        IRepository<AIDraft> drafts,
        IRepository<CleanupReview> reviews,
        IRepository<ExtractedSchedule> schedules,
        IRepository<SecurityAlert> alerts,
        IRepository<AppConfiguration> config,
        INotificationService notifications,
        ILogger<DbMaintenanceBackgroundJob> logger)
    {
        _drafts = drafts;
        _reviews = reviews;
        _schedules = schedules;
        _alerts = alerts;
        _config = config;
        _notifications = notifications;
        _logger = logger;
    }

    public async Task<DbMaintenanceResult> RunAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var cutoff = now - Retention;

        var draftsCount = (int)await _drafts.CountAsync(
            d => d.Status != DraftStatus.Pending &&
                 ((d.ProcessedAt != null && d.ProcessedAt < cutoff) ||
                  (d.ProcessedAt == null && d.UpdatedAt < cutoff)), ct);
        if (draftsCount > 0)
        {
            await _drafts.DeleteManyAsync(
                d => d.Status != DraftStatus.Pending &&
                     ((d.ProcessedAt != null && d.ProcessedAt < cutoff) ||
                      (d.ProcessedAt == null && d.UpdatedAt < cutoff)), ct);
        }

        var reviewsCount = (int)await _reviews.CountAsync(
            r => r.Status != CleanupReviewStatus.Pending && r.UpdatedAt < cutoff, ct);
        if (reviewsCount > 0)
        {
            await _reviews.DeleteManyAsync(
                r => r.Status != CleanupReviewStatus.Pending && r.UpdatedAt < cutoff, ct);
        }

        var schedulesCount = (int)await _schedules.CountAsync(
            s => s.Status == ScheduleStatus.Confirmed && s.StartTime < cutoff, ct);
        if (schedulesCount > 0)
        {
            await _schedules.DeleteManyAsync(
                s => s.Status == ScheduleStatus.Confirmed && s.StartTime < cutoff, ct);
        }

        var alertsCount = (int)await _alerts.CountAsync(
            a => a.IsResolved &&
                 ((a.ResolvedAt != null && a.ResolvedAt < cutoff) ||
                  (a.ResolvedAt == null && a.UpdatedAt < cutoff)), ct);
        if (alertsCount > 0)
        {
            await _alerts.DeleteManyAsync(
                a => a.IsResolved &&
                     ((a.ResolvedAt != null && a.ResolvedAt < cutoff) ||
                      (a.ResolvedAt == null && a.UpdatedAt < cutoff)), ct);
        }

        var result = new DbMaintenanceResult(draftsCount, reviewsCount, schedulesCount, alertsCount);
        await SaveLastResultAsync(now, result, ct);

        _logger.LogInformation(
            "Weekly DB maintenance completed. Deleted {Total} stale records (drafts={Drafts}, reviews={Reviews}, schedules={Schedules}, alerts={Alerts}).",
            result.TotalDeleted, result.DraftsDeleted, result.ReviewsDeleted, result.SchedulesDeleted, result.AlertsDeleted);

        if (result.TotalDeleted > 0)
        {
            await _notifications.SendNotificationAsync(
                "🧹 Dọn dẹp DB định kỳ",
                $"Đã xóa {result.TotalDeleted} bản ghi đã xử lý quá 30 ngày (nháp: {draftsCount}, duyệt rác: {reviewsCount}, lịch: {schedulesCount}, cảnh báo: {alertsCount}).",
                "silent",
                ct);
        }

        return result;
    }

    private async Task SaveLastResultAsync(DateTime utcNow, DbMaintenanceResult result, CancellationToken ct)
    {
        var serialized = $"{utcNow:O}|{result.TotalDeleted}|{result.DraftsDeleted}|{result.ReviewsDeleted}|{result.SchedulesDeleted}|{result.AlertsDeleted}";
        var existing = await _config.FindOneAsync(c => c.Key == LastResultConfigKey, ct);
        if (existing != null)
        {
            existing.Value = serialized;
            existing.UpdatedAt = utcNow;
            await _config.UpdateAsync(existing, ct);
        }
        else
        {
            await _config.CreateAsync(new AppConfiguration
            {
                Key = LastResultConfigKey,
                Value = serialized
            }, ct);
        }
    }

    public static bool TryParseLastResult(string? raw, out DateTime ranAtUtc, out DbMaintenanceResult result)
    {
        ranAtUtc = default;
        result = new DbMaintenanceResult(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw)) return false;

        var parts = raw.Split('|');
        if (parts.Length != 6) return false;

        if (!DateTime.TryParse(parts[0], null, System.Globalization.DateTimeStyles.RoundtripKind, out ranAtUtc))
            return false;

        if (!int.TryParse(parts[2], out var drafts) ||
            !int.TryParse(parts[3], out var reviews) ||
            !int.TryParse(parts[4], out var schedules) ||
            !int.TryParse(parts[5], out var alerts))
            return false;

        result = new DbMaintenanceResult(drafts, reviews, schedules, alerts);
        return true;
    }
}
