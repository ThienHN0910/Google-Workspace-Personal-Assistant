using GOpsHub.Application.Common.Interfaces;
using Microsoft.Extensions.Logging;

namespace GOpsHub.Application.Features.Notifications;

/// <summary>
/// Daily probe of the Google refresh token (a real token exchange, not just a DB flag). A dead token is what makes
/// the inbox cleanup silently stop, so this alerts Telegram/Discord (max once per day) and flags the dashboard.
/// </summary>
public class GoogleTokenHealthJob
{
    private readonly IGoogleConnectionMonitor _monitor;
    private readonly ILogger<GoogleTokenHealthJob> _logger;

    public GoogleTokenHealthJob(IGoogleConnectionMonitor monitor, ILogger<GoogleTokenHealthJob> logger)
    {
        _monitor = monitor;
        _logger = logger;
    }

    public async Task RunAsync(CancellationToken ct = default)
    {
        var health = await _monitor.VerifyAsync(ct);
        if (health.IsConnected)
            _logger.LogInformation("Google token health OK (access token valid until {Expires:o}).", health.TokenExpiresAt);
        else
            _logger.LogWarning("Google token health FAILED: {Error}", health.Error ?? "not connected");
    }
}
