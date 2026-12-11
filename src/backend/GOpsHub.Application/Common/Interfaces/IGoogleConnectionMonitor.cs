namespace GOpsHub.Application.Common.Interfaces;

/// <summary>Snapshot of the admin's Google OAuth connection.</summary>
public class GoogleConnectionHealth
{
    public bool IsConnected { get; set; }
    public bool ReauthRequired { get; set; }
    public string? Error { get; set; }
    public DateTime? ErrorAt { get; set; }
    public DateTime? TokenExpiresAt { get; set; }
    public DateTime? LastRefreshOkAt { get; set; }
    public string ReconnectUrl { get; set; } = string.Empty;
}

/// <summary>
/// Tracks whether Google access still works. Background jobs call <see cref="EnsureHealthyAsync"/> first so they
/// stop hammering Google (and silently "succeeding" with zero emails) once the refresh token is dead.
/// </summary>
public interface IGoogleConnectionMonitor
{
    /// <summary>Read-only view of the stored state (no Google call).</summary>
    Task<GoogleConnectionHealth> GetStatusAsync(CancellationToken ct = default);

    /// <summary>
    /// Cheap pre-flight for jobs: false when Google is not connected or needs re-login.
    /// Sends at most one alert per day when it returns false.
    /// </summary>
    Task<bool> EnsureHealthyAsync(CancellationToken ct = default);

    /// <summary>Forces a real refresh-token exchange (used by the daily health job). Recovers the flag if Google accepts it.</summary>
    Task<GoogleConnectionHealth> VerifyAsync(CancellationToken ct = default);
}
