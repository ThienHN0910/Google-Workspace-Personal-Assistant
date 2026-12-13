using System.Net;
using System.Text;
using GOpsHub.Application.Common;
using GOpsHub.Application.Common.Interfaces;
using GOpsHub.Domain.Entities;
using GOpsHub.Domain.Enums;
using GOpsHub.Domain.Interfaces;
using Microsoft.Extensions.Logging;

namespace GOpsHub.Application.Features.Notifications;

/// <summary>
/// One evening summary instead of a stream of pings: emails cleaned, money in/out, things waiting for approval,
/// security alerts, AI quota and Google connection health. Also doubles as a liveness heartbeat.
/// </summary>
public class DailyDigestJob
{
    private readonly IRepository<CleanupLog> _cleanupLogs;
    private readonly IRepository<EmailActionLog> _actionLogs;
    private readonly IRepository<CleanupReview> _reviews;
    private readonly IRepository<Transaction> _transactions;
    private readonly IRepository<SecurityAlert> _alerts;
    private readonly IRepository<AIDraft> _drafts;
    private readonly IRepository<ExtractedSchedule> _schedules;
    private readonly IRepository<AppConfiguration> _config;
    private readonly IAiUsageTracker _usage;
    private readonly IGoogleConnectionMonitor _google;
    private readonly INotificationService _notifications;
    private readonly ILogger<DailyDigestJob> _logger;

    public DailyDigestJob(
        IRepository<CleanupLog> cleanupLogs,
        IRepository<EmailActionLog> actionLogs,
        IRepository<CleanupReview> reviews,
        IRepository<Transaction> transactions,
        IRepository<SecurityAlert> alerts,
        IRepository<AIDraft> drafts,
        IRepository<ExtractedSchedule> schedules,
        IRepository<AppConfiguration> config,
        IAiUsageTracker usage,
        IGoogleConnectionMonitor google,
        INotificationService notifications,
        ILogger<DailyDigestJob> logger)
    {
        _cleanupLogs = cleanupLogs;
        _actionLogs = actionLogs;
        _reviews = reviews;
        _transactions = transactions;
        _alerts = alerts;
        _drafts = drafts;
        _schedules = schedules;
        _config = config;
        _usage = usage;
        _google = google;
        _notifications = notifications;
        _logger = logger;
    }

    public async Task RunAsync(CancellationToken ct = default)
    {
        var enabled = await _config.FindOneAsync(c => c.Key == "DailyDigestEnabled", ct);
        if (enabled != null && bool.TryParse(enabled.Value, out var on) && !on)
        {
            _logger.LogInformation("Daily digest disabled in settings; skipping.");
            return;
        }

        var (title, body) = await BuildAsync(DateTime.UtcNow, ct);
        await _notifications.SendNotificationAsync(title, body, "info", ct);
        _logger.LogInformation("Daily digest sent.");
    }

    public async Task<(string Title, string Body)> BuildAsync(DateTime utcNow, CancellationToken ct)
    {
        var start = VietnamTime.StartOfTodayUtc(utcNow);
        var end = start.AddDays(1);
        var vnNow = VietnamTime.ToLocal(utcNow);

        var cleanupRuns = await _cleanupLogs.FindAsync(x => x.ExecutedAt >= start && x.ExecutedAt < end, ct);
        var trashed = cleanupRuns.Sum(x => x.TotalTrashed);
        var urgent = await _actionLogs.CountAsync(x => x.Action == "UrgentNotified" && x.ExecutedAt >= start && x.ExecutedAt < end, ct);

        var pendingReviews = await _reviews.CountAsync(x => x.Status == CleanupReviewStatus.Pending, ct);
        var pendingDrafts = await _drafts.CountAsync(x => x.Status == DraftStatus.Pending, ct);
        var pendingSchedules = await _schedules.CountAsync(x => x.Status == ScheduleStatus.PendingConfirm, ct);
        var openAlerts = await _alerts.CountAsync(x => !x.IsResolved, ct);

        var todayTx = await _transactions.FindAsync(x => x.TransactionDate >= start && x.TransactionDate < end, ct);
        var spent = todayTx.Where(x => x.TransactionType == TransactionType.Debit).Sum(x => x.Amount);
        var received = todayTx.Where(x => x.TransactionType == TransactionType.Credit).Sum(x => x.Amount);

        var usage = await _usage.GetCurrentMonthlyUsageAsync(ct);
        var google = await _google.GetStatusAsync(ct);

        var sb = new StringBuilder();
        sb.AppendLine($"<b>📬 Email</b>: đã dọn <b>{trashed}</b> thư vào Thùng rác" +
                      (urgent > 0 ? $", <b>{urgent}</b> thư khẩn cần bạn xử lý" : string.Empty));
        sb.AppendLine($"<b>💳 Tài chính</b>: chi <b>{Vnd(spent)}</b> • thu <b>{Vnd(received)}</b> ({todayTx.Count} giao dịch)");

        var waiting = new List<string>();
        if (pendingReviews > 0) waiting.Add($"{pendingReviews} mail chờ duyệt dọn");
        if (pendingDrafts > 0) waiting.Add($"{pendingDrafts} bản nháp AI");
        if (pendingSchedules > 0) waiting.Add($"{pendingSchedules} lịch hẹn chờ xác nhận");
        sb.AppendLine(waiting.Count > 0
            ? $"<b>⏳ Chờ bạn</b>: {string.Join(" • ", waiting)}"
            : "<b>⏳ Chờ bạn</b>: không có gì");

        if (openAlerts > 0) sb.AppendLine($"<b>🚨 Drive Guard</b>: {openAlerts} cảnh báo chưa xử lý");
        sb.AppendLine($"<b>🤖 AI tháng này</b>: {usage.TotalTokens:N0} token");

        if (vnNow.DayOfWeek == DayOfWeek.Sunday)
        {
            var maintConf = await _config.FindOneAsync(c => c.Key == DbMaintenanceBackgroundJob.LastResultConfigKey, ct);
            if (DbMaintenanceBackgroundJob.TryParseLastResult(maintConf?.Value, out var ranAtUtc, out var maint) &&
                utcNow - ranAtUtc <= TimeSpan.FromHours(24) &&
                maint.TotalDeleted > 0)
            {
                sb.AppendLine($"<b>🧹 Dọn DB tuần</b>: đã xóa <b>{maint.TotalDeleted}</b> bản ghi đã xử lý (&gt;30 ngày)");
            }
        }

        sb.Append(google.IsConnected
            ? "<b>🔑 Google</b>: kết nối bình thường ✅"
            : $"<b>🔑 Google</b>: ⚠️ cần đăng nhập lại" +
              (string.IsNullOrEmpty(google.ReconnectUrl) ? string.Empty : $" — <a href=\"{google.ReconnectUrl}\">đăng nhập</a>"));

        return ($"📊 Báo cáo ngày {vnNow:dd/MM/yyyy}", sb.ToString());
    }

    private static string Vnd(decimal amount) => WebUtility.HtmlEncode($"{amount:N0} ₫");
}
