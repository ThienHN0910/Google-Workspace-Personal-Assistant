using GOpsHub.Application.Common;
using GOpsHub.Application.Common.Interfaces;
using GOpsHub.Domain.Entities;
using GOpsHub.Domain.Interfaces;
using GOpsHub.Infrastructure.GoogleApis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace GOpsHub.Infrastructure.Security;

public class GoogleConnectionMonitor : IGoogleConnectionMonitor
{
    private static readonly TimeSpan AlertInterval = TimeSpan.FromHours(20);
    private static readonly SemaphoreSlim AlertGate = new(1, 1);

    private readonly IRepository<AdminUser> _userRepo;
    private readonly IAdminGoogleCredentialProvider _credentials;
    private readonly INotificationService _notifications;
    private readonly IConfiguration _configuration;
    private readonly ILogger<GoogleConnectionMonitor> _logger;

    public GoogleConnectionMonitor(
        IRepository<AdminUser> userRepo,
        IAdminGoogleCredentialProvider credentials,
        INotificationService notifications,
        IConfiguration configuration,
        ILogger<GoogleConnectionMonitor> logger)
    {
        _userRepo = userRepo;
        _credentials = credentials;
        _notifications = notifications;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<GoogleConnectionHealth> GetStatusAsync(CancellationToken ct = default)
    {
        var user = await LoadAdminAsync(ct);
        return ToHealth(user);
    }

    public async Task<bool> EnsureHealthyAsync(CancellationToken ct = default)
    {
        var user = await LoadAdminAsync(ct);
        if (user == null || string.IsNullOrEmpty(user.GoogleRefreshToken))
        {
            await AlertIfDueAsync(user, "Chưa kết nối Google hoặc thiếu refresh token.", ct);
            return false;
        }

        if (!user.GoogleReauthRequired)
        {
            // Triggers a refresh when the access token is about to expire; marks the flag if Google says invalid_grant.
            var credential = await _credentials.GetCredentialAsync("HealthCheck", ct);
            user = await LoadAdminAsync(ct);
            if (credential != null && user is { GoogleReauthRequired: false }) return true;
        }

        await AlertIfDueAsync(user, user?.GoogleAuthError ?? "Không lấy được quyền truy cập Google.", ct);
        return false;
    }

    public async Task<GoogleConnectionHealth> VerifyAsync(CancellationToken ct = default)
    {
        var user = await LoadAdminAsync(ct);
        if (user == null || string.IsNullOrEmpty(user.GoogleRefreshToken))
        {
            await AlertIfDueAsync(user, "Chưa kết nối Google hoặc thiếu refresh token.", ct);
            return ToHealth(user);
        }

        var credential = await _credentials.GetCredentialAsync("DailyTokenCheck", forceRefresh: true, ct);
        user = await LoadAdminAsync(ct);
        if (credential == null || user is not { GoogleReauthRequired: false })
        {
            // Transient failures (network) are not flagged by the provider; still report so the admin knows.
            await AlertIfDueAsync(user, user?.GoogleAuthError ?? "Không làm mới được token Google (lỗi tạm thời hoặc mạng).", ct);
        }

        return ToHealth(user);
    }

    private async Task<AdminUser?> LoadAdminAsync(CancellationToken ct)
    {
        var adminEmail = AdminAccount.ResolveEmail(_configuration);
        return await _userRepo.FindOneAsync(u => u.Email == adminEmail, ct);
    }

    private GoogleConnectionHealth ToHealth(AdminUser? user) => new()
    {
        IsConnected = user != null && !string.IsNullOrEmpty(user.GoogleAccessToken) &&
                      !string.IsNullOrEmpty(user.GoogleRefreshToken) && !user.GoogleReauthRequired,
        ReauthRequired = user?.GoogleReauthRequired ?? false,
        Error = user?.GoogleAuthError,
        ErrorAt = user?.GoogleAuthErrorAt,
        TokenExpiresAt = user?.GoogleTokenExpiresAt,
        LastRefreshOkAt = user?.GoogleLastRefreshOkAt,
        ReconnectUrl = BuildReconnectUrl()
    };

    private string BuildReconnectUrl()
    {
        var frontend = (_configuration["FRONTEND_URL"] ?? string.Empty).Trim().TrimEnd('/');
        var backend = (_configuration["BACKEND_URL"] ?? string.Empty).Trim().TrimEnd('/');
        // Prefer HTTPS frontend proxy (/api/* -> MonsterASP) so Telegram/Discord links are HTTPS too.
        var origin = frontend.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? frontend : backend;
        if (origin.Length == 0) return string.Empty;
        var url = $"{origin}/api/v1/auth/google-redirect";
        return frontend.Length == 0 ? url : $"{url}?returnUrl={Uri.EscapeDataString(frontend)}";
    }

    private async Task AlertIfDueAsync(AdminUser? user, string reason, CancellationToken ct)
    {
        // Admin hasn't signed in once yet: stay quiet on Telegram/Discord until there is a real account to reconnect.
        if (user == null)
        {
            _logger.LogInformation("Google connection not initialized yet; skipping external re-auth alert.");
            return;
        }

        await AlertGate.WaitAsync(ct);
        try
        {
            if (user.GoogleAuthAlertedAt.HasValue &&
                DateTime.UtcNow - user.GoogleAuthAlertedAt.Value < AlertInterval)
            {
                return;
            }

            var link = BuildReconnectUrl();
            var message = "Các tác vụ tự động (dọn mail, đồng bộ ngân hàng, lịch, Drive) đã <b>tạm dừng</b> vì Google không còn cho phép truy cập.\n" +
                          $"Lý do: <code>{System.Net.WebUtility.HtmlEncode(reason)}</code>\n" +
                          (link.Length > 0
                              ? $"👉 <a href=\"{link}\">Đăng nhập Google lại</a> để tiếp tục. Hệ thống sẽ tự chạy lại sau khi bạn đăng nhập."
                              : "Hãy vào G-Ops Hub và đăng nhập Google lại để tiếp tục.");

            try
            {
                await _notifications.SendNotificationAsync("🔑 Cần đăng nhập Google lại", message, "critical", ct);
                user.GoogleAuthAlertedAt = DateTime.UtcNow;
                await _userRepo.UpdateAsync(user, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send Google re-authentication alert.");
            }
        }
        finally
        {
            AlertGate.Release();
        }
    }
}
