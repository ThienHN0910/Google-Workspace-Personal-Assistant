using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using GOpsHub.Application.Common;
using GOpsHub.Application.Common.CQRS;
using GOpsHub.Application.Common.Interfaces;
using GOpsHub.Application.Common.Models;
using GOpsHub.Application.Features.Auth.Commands;
using GOpsHub.Domain.Entities;
using GOpsHub.Domain.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;

namespace GOpsHub.API.Controllers;

[ApiController]
[Route("api/v1/[controller]")]
public class AuthController : ControllerBase
{
    private const string OAuthCookie = "gwpa_google_oauth";
    private static readonly TimeSpan OAuthLifetime = TimeSpan.FromMinutes(10);
    private static readonly ConcurrentDictionary<string, OAuthAttempt> OAuthAttempts = new();
    private static readonly ConcurrentDictionary<string, (string Jwt, DateTime ExpiresAt)> _exchangeCodes = new();
    private static readonly HttpClient GoogleUserInfoClient = new();
    private readonly HttpClient _httpClient;
    private readonly IDispatcher _dispatcher;
    private readonly IGoogleTokenService _tokenService;
    private readonly IRepository<AdminUser> _userRepository;
    private readonly IJwtService _jwtService;
    private readonly ITokenEncryptionService _encryptionService;
    private readonly IConfiguration _configuration;
    private readonly IGoogleConnectionMonitor? _googleMonitor;

    public AuthController(
        IDispatcher dispatcher,
        IGoogleTokenService tokenService,
        IRepository<AdminUser> userRepository,
        IJwtService jwtService,
        ITokenEncryptionService encryptionService,
        IConfiguration configuration,
        IGoogleConnectionMonitor? googleMonitor = null,
        HttpClient? httpClient = null)
    {
        _googleMonitor = googleMonitor;
        _dispatcher = dispatcher;
        _tokenService = tokenService;
        _userRepository = userRepository;
        _jwtService = jwtService;
        _encryptionService = encryptionService;
        _configuration = configuration;
        _httpClient = httpClient ?? GoogleUserInfoClient;
    }

    /// <summary>
    /// Authenticate Admin user via Google OAuth ID Token (legacy/fallback)
    /// </summary>
    [HttpPost("google-login")]
    [AllowAnonymous]
    public async Task<ActionResult<ApiResponse<GoogleLoginResult>>> GoogleLogin([FromBody] GoogleLoginCommand command)
    {
        var result = await _dispatcher.SendAsync(command);
        return Ok(ApiResponse<GoogleLoginResult>.Ok(result, "Đăng nhập thành công."));
    }

    /// <summary>
    /// Sign in with Google and authorize Workspace for background jobs.
    /// </summary>
    [HttpGet("google-redirect")]
    [AllowAnonymous]
    public IActionResult GoogleRedirect([FromQuery] string? returnUrl)
    {
        var origin = ResolveAllowedFrontendOrigin(returnUrl ?? Request.Headers.Referer.ToString(), _configuration);
        var callbackOrigin = new Uri(GetOAuthRedirectUri()).GetLeftPart(UriPartial.Authority);
        // Set the OAuth cookie on the callback's public host, including when the login started through another host.
        return Redirect($"{callbackOrigin}/api/v1/auth/google-continue?returnUrl={Uri.EscapeDataString(origin)}");
    }

    [HttpGet("google-continue")]
    [AllowAnonymous]
    public IActionResult GoogleContinue([FromQuery] string? returnUrl)
    {
        var origin = ResolveAllowedFrontendOrigin(returnUrl, _configuration);
        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var now = DateTime.UtcNow;
        foreach (var entry in OAuthAttempts)
            if (entry.Value.ExpiresAt <= now)
                OAuthAttempts.TryRemove(entry.Key, out _);

        OAuthAttempts[state] = new OAuthAttempt(origin, now.Add(OAuthLifetime));
        Response.Cookies.Append(OAuthCookie, state, GetOAuthCookieOptions());
        return Redirect(_tokenService.GetAuthorizationUrl(GetOAuthRedirectUri(), state));
    }

    /// <summary>
    /// Step 2: Google calls back with authorization code → exchange for tokens → redirect to frontend
    /// </summary>
    [HttpGet("google-callback")]
    [AllowAnonymous]
    public async Task<IActionResult> GoogleCallback([FromQuery] string? code, [FromQuery] string? state, [FromQuery] string? error, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(state) || !string.Equals(state, Request.Cookies[OAuthCookie], StringComparison.Ordinal)
            || !OAuthAttempts.TryRemove(state, out var attempt) || attempt.ExpiresAt <= DateTime.UtcNow)
        {
            return RedirectWithError(ResolveAllowedFrontendOrigin(null, _configuration),
                "Phiên xác thực Google đã hết hạn hoặc không hợp lệ. Vui lòng thử lại.");
        }
        Response.Cookies.Delete(OAuthCookie, GetOAuthCookieOptions());
        var frontendUrl = attempt.FrontendOrigin;

        if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code))
        {
            return RedirectWithError(frontendUrl, "Bạn chưa hoàn tất xác thực Google.");
        }

        try
        {
            var redirectUri = GetOAuthRedirectUri();
            var tokenResult = await _tokenService.ExchangeCodeAsync(code, redirectUri, ct);

            // Get user info from Google
            var userInfo = await GetGoogleUserInfoAsync(tokenResult.AccessToken, ct);
            if (userInfo == null || !userInfo.EmailVerified || string.IsNullOrWhiteSpace(userInfo.Sub))
            {
                return RedirectWithError(frontendUrl, "Không thể xác minh tài khoản Google.");
            }

            var adminEmail = AdminAccount.ResolveEmail(_configuration);
            if (!AdminAccount.IsAdmin(userInfo.Email, _configuration))
            {
                return RedirectWithError(frontendUrl, "Tài khoản Google này không có quyền truy cập.");
            }

            if (!tokenResult.HasWorkspaceScopes)
                return RedirectWithError(frontendUrl, "Google chưa cấp đủ quyền. Hãy đăng nhập lại và cấp đủ quyền.");

            var user = await _userRepository.FindOneAsync(u => u.Email == adminEmail, ct);
            var isNew = user == null;
            if (user == null)
            {
                user = new AdminUser
                {
                    Email = adminEmail,
                    DisplayName = userInfo.Name,
                    AvatarUrl = userInfo.Picture,
                    GoogleId = userInfo.Sub,
                };
            }
            else if (!string.IsNullOrEmpty(user.GoogleId) && user.GoogleId != userInfo.Sub)
            {
                return RedirectWithError(frontendUrl, "Tài khoản Google này không khớp với tài khoản đã đăng ký.");
            }

            if (string.IsNullOrWhiteSpace(tokenResult.RefreshToken))
            {
                if (user.GoogleReauthRequired || !CanReadRefreshToken(user.GoogleRefreshToken))
                    return RedirectWithError(frontendUrl, "Google chưa cấp quyền truy cập ngoại tuyến. Hãy đăng nhập lại.");
            }
            else
            {
                user.GoogleRefreshToken = _encryptionService.Encrypt(tokenResult.RefreshToken);
            }

            user.GoogleId = userInfo.Sub;
            user.GoogleAccessToken = _encryptionService.Encrypt(tokenResult.AccessToken);
            user.GoogleTokenExpiresAt = DateTime.UtcNow.AddSeconds(tokenResult.ExpiresInSeconds);
            user.GoogleReauthRequired = false;
            user.GoogleAuthError = null;
            user.GoogleAuthErrorAt = null;
            user.GoogleAuthAlertedAt = null;
            user.GoogleLastRefreshOkAt = DateTime.UtcNow;
            user.DisplayName = userInfo.Name;
            user.AvatarUrl = userInfo.Picture;
            user.LastLoginAt = DateTime.UtcNow;

            if (isNew)
                await _userRepository.CreateAsync(user, ct);
            else
                await _userRepository.UpdateAsync(user, ct);

            // Generate internal JWT
            var jwt = _jwtService.GenerateToken(user);

            // One-time 60s exchange code to avoid exposing raw JWT in redirect URL
            var exchangeCode = Guid.NewGuid().ToString("N");
            _exchangeCodes[exchangeCode] = (jwt, DateTime.UtcNow.AddSeconds(60));

            // Prune expired codes
            var now = DateTime.UtcNow;
            foreach (var kvp in _exchangeCodes)
            {
                if (kvp.Value.ExpiresAt <= now)
                {
                    _exchangeCodes.TryRemove(kvp.Key, out _);
                }
            }

            // Redirect to frontend with one-time exchange code
            return Redirect($"{frontendUrl}/login?code={exchangeCode}");
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return RedirectWithError(frontendUrl, "Không thể hoàn tất xác thực Google. Vui lòng thử lại.");
        }
    }

    private bool CanReadRefreshToken(string? encryptedToken)
    {
        if (string.IsNullOrWhiteSpace(encryptedToken)) return false;

        try
        {
            return !string.IsNullOrWhiteSpace(_encryptionService.Decrypt(encryptedToken));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            return false;
        }
    }

    private CookieOptions GetOAuthCookieOptions() => new()
    {
        HttpOnly = true,
        Secure = new Uri(GetOAuthRedirectUri()).Scheme == Uri.UriSchemeHttps,
        SameSite = SameSiteMode.Lax,
        Path = "/api/v1/auth",
        MaxAge = OAuthLifetime,
        IsEssential = true
    };

    private IActionResult RedirectWithError(string frontendUrl, string message) =>
        Redirect($"{frontendUrl}/login?error={Uri.EscapeDataString(message)}");

    private sealed record OAuthAttempt(string FrontendOrigin, DateTime ExpiresAt);

    /// <summary>
    /// Exchange one-time auth code for JWT token
    /// </summary>
    [HttpPost("exchange")]
    [AllowAnonymous]
    public ActionResult<ApiResponse<string>> ExchangeCode([FromBody] ExchangeCodeRequest request)
    {
        if (string.IsNullOrWhiteSpace(request?.Code))
        {
            return BadRequest(ApiResponse<string>.Fail("Mã xác thực không hợp lệ."));
        }

        if (_exchangeCodes.TryRemove(request.Code, out var entry))
        {
            if (entry.ExpiresAt > DateTime.UtcNow)
            {
                return Ok(ApiResponse<string>.Ok(entry.Jwt, "Xác thực thành công."));
            }
        }

        return BadRequest(ApiResponse<string>.Fail("Mã xác thực không hợp lệ hoặc đã hết hạn."));
    }

    /// <summary>
    /// Check current authenticated Admin user
    /// </summary>
    [HttpGet("me")]
    [Authorize]
    public IActionResult GetCurrentUser()
    {
        var email = User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;
        var name = User.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value;
        var id = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

        return Ok(ApiResponse<object>.Ok(new
        {
            Id = id,
            Email = email,
            DisplayName = name,
            Role = "Admin"
        }));
    }

    /// <summary>
    /// Check if Google tokens are connected
    /// </summary>
    [HttpGet("google-status")]
    [Authorize]
    public async Task<IActionResult> GetGoogleConnectionStatus(CancellationToken ct)
    {
        var email = User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;
        if (string.IsNullOrEmpty(email))
            return Ok(ApiResponse<object>.Ok(new { IsConnected = false }));

        if (_googleMonitor != null)
        {
            var health = await _googleMonitor.GetStatusAsync(ct);
            return Ok(ApiResponse<object>.Ok(new
            {
                health.IsConnected,
                health.ReauthRequired,
                health.Error,
                health.ErrorAt,
                health.LastRefreshOkAt,
                health.ReconnectUrl,
                health.TokenExpiresAt
            }));
        }

        var user = await _userRepository.FindOneAsync(u => u.Email == email, ct);
        var isConnected = user != null
            && !string.IsNullOrEmpty(user.GoogleAccessToken)
            && !string.IsNullOrEmpty(user.GoogleRefreshToken)
            && !user.GoogleReauthRequired;

        return Ok(ApiResponse<object>.Ok(new
        {
            IsConnected = isConnected,
            ReauthRequired = user?.GoogleReauthRequired ?? false,
            Error = user?.GoogleAuthError,
            ErrorAt = user?.GoogleAuthErrorAt,
            LastRefreshOkAt = user?.GoogleLastRefreshOkAt,
            ReconnectUrl = (string?)null,
            TokenExpiresAt = user?.GoogleTokenExpiresAt
        }));
    }

    private string GetOAuthRedirectUri() => ResolveOAuthRedirectUri(_configuration);

    /// <summary>
    /// Resolves the OAuth callback URL. When the frontend runs behind an HTTPS reverse proxy (e.g. Vercel rewriting
    /// /api/* to an HTTP-only MonsterASP origin), Google requires an HTTPS redirect_uri for "In production" OAuth apps,
    /// so an https:// FRONTEND_URL takes precedence over a stale http:// non-localhost GOOGLE_REDIRECT_URI or BACKEND_URL.
    /// </summary>
    [NonAction]
    public static string ResolveOAuthRedirectUri(IConfiguration configuration)
    {
        const string callbackPath = "/api/v1/auth/google-callback";
        var explicitUri = configuration["GOOGLE_REDIRECT_URI"]?.Trim();
        if (!string.IsNullOrEmpty(explicitUri) && (explicitUri.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || IsLoopbackUri(explicitUri)))
        {
            return explicitUri;
        }

        var frontendUrl = configuration["FRONTEND_URL"]?.Trim().TrimEnd('/');
        if (!string.IsNullOrEmpty(frontendUrl) && frontendUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return $"{frontendUrl}{callbackPath}";
        }

        if (!string.IsNullOrEmpty(explicitUri))
        {
            return explicitUri;
        }

        var backendUrl = configuration["BACKEND_URL"]?.Trim().TrimEnd('/') ?? "http://localhost:55763";
        return $"{backendUrl}{callbackPath}";
    }

    private static bool IsLoopbackUri(string value)
        => Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.IsLoopback;

    /// <summary>
    /// Restricts OAuth redirect targets to configured FRONTEND_URL origins
    /// so an untrusted returnUrl/state parameter cannot hijack the one-time exchange code.
    /// </summary>
    [NonAction]
    public static string ResolveAllowedFrontendOrigin(string? candidate, IConfiguration configuration)
    {
        var configuredOrigins = (configuration["FRONTEND_URL"] ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(u => Uri.TryCreate(u.TrimEnd('/'), UriKind.Absolute, out var parsed)
                ? $"{parsed.Scheme}://{parsed.Authority}"
                : null)
            .Where(o => o != null)
            .Cast<string>()
            .ToList();

        var fallbackOrigin = configuredOrigins.FirstOrDefault() ?? "http://localhost:5173";

        if (string.IsNullOrWhiteSpace(candidate) ||
            !Uri.TryCreate(candidate, UriKind.Absolute, out var candidateUri) ||
            (candidateUri.Scheme != Uri.UriSchemeHttp && candidateUri.Scheme != Uri.UriSchemeHttps))
        {
            return fallbackOrigin;
        }

        var candidateOrigin = $"{candidateUri.Scheme}://{candidateUri.Authority}";
        if (configuredOrigins.Contains(candidateOrigin, StringComparer.OrdinalIgnoreCase))
        {
            return candidateOrigin;
        }

        return fallbackOrigin;
    }

    private async Task<GoogleUserInfo?> GetGoogleUserInfoAsync(string accessToken, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://www.googleapis.com/oauth2/v3/userinfo");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
        var response = await _httpClient.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) return null;

        var json = await response.Content.ReadAsStringAsync(ct);
        return System.Text.Json.JsonSerializer.Deserialize<GoogleUserInfo>(json, new System.Text.Json.JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });
    }
}

public record ExchangeCodeRequest(string Code);

internal class GoogleUserInfo
{
    public string Sub { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    [JsonPropertyName("email_verified")]
    public bool EmailVerified { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Picture { get; set; } = string.Empty;
}
