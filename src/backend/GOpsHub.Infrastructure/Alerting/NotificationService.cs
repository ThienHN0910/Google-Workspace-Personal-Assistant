using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GOpsHub.Application.Common.Interfaces;
using GOpsHub.Domain.Entities;
using GOpsHub.Domain.Interfaces;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace GOpsHub.Infrastructure.Alerting;

public class NotificationService : INotificationService
{
    private const string TelegramLinkPattern = @"<a\s+href=""([^""]+)"">(.*?)</a>";
    private static readonly HttpClient MessengerHttpClient = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(8)
    };
    private readonly HttpClient _httpClient;
    private readonly HttpClient _messengerClient;
    private readonly Uri? _messengerEndpoint;
    private readonly Uri? _messengerDashboard;
    private readonly string? _messengerSecret;
    private readonly string? _discordWebhookUrl;
    private readonly string? _telegramBotToken;
    private readonly string? _telegramChatId;
    private readonly IRepository<AppConfiguration>? _configRepo;
    private readonly ILogger<NotificationService> _logger;
    private readonly IHubContext<NotificationHub> _hubContext;

    public NotificationService(
        IConfiguration configuration,
        ILogger<NotificationService> logger,
        IHubContext<NotificationHub> hubContext,
        IRepository<AppConfiguration>? configRepo = null,
        HttpMessageHandler? httpMessageHandler = null)
    {
        _httpClient = httpMessageHandler != null
            ? new HttpClient(httpMessageHandler, disposeHandler: false)
            : new HttpClient();
        _messengerClient = httpMessageHandler == null ? MessengerHttpClient : _httpClient;
        _discordWebhookUrl = configuration["Alerting:DiscordWebhookUrl"] 
            ?? configuration["ALERTING__DISCORDWEBHOOKURL"] 
            ?? configuration["ALERTING_DISCORD_WEBHOOK_URL"];
        _telegramBotToken = configuration["Telegram:BotToken"] ?? configuration["TELEGRAM_BOT_TOKEN"];
        _telegramChatId = configuration["Telegram:ChatId"] ?? configuration["TELEGRAM_CHAT_ID"];
        _logger = logger;
        _hubContext = hubContext;
        _configRepo = configRepo;

        if (bool.TryParse(configuration["Messenger:Enabled"], out var enabled) && enabled)
        {
            var endpoint = GetHttpsUri(configuration["Messenger:Endpoint"]);
            var frontend = configuration["FRONTEND_URL"]?.Split(',')[0].Trim();
            var dashboardOrigin = GetHttpsUri(frontend)?.GetLeftPart(UriPartial.Authority);
            var secret = configuration["Messenger:SharedSecret"]?.Trim();
            if (endpoint != null && dashboardOrigin != null && secret is { Length: >= 32 } && !secret.Any(char.IsWhiteSpace))
            {
                _messengerEndpoint = endpoint;
                _messengerDashboard = new Uri(dashboardOrigin + "/dashboard");
                _messengerSecret = secret;
            }
            else
            {
                _logger.LogWarning("Messenger alerting is enabled but its endpoint, shared secret or frontend URL is invalid.");
            }
        }
    }

    private static Uri? GetHttpsUri(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Fragment) && string.IsNullOrEmpty(uri.Query)
            ? uri
            : null;

    // Same title+message pushed to Telegram/Discord at most once per window (stops 429/quota alert storms).
    private static readonly Dictionary<string, DateTime> RecentExternalPushes = new();
    private static readonly Dictionary<string, DateTime> RecentMessengerPushes = new();
    private static readonly object DedupeLock = new();
    private static readonly TimeSpan DedupeWindow = TimeSpan.FromHours(6);

    /// <summary>
    /// Type "silent" = dashboard (SignalR) only. Used for routine events that are summarised in the daily digest
    /// instead of pinging Telegram/Discord one by one.
    /// </summary>
    public const string SilentType = "silent";

    private static bool TryClaimPush(Dictionary<string, DateTime> recentPushes, string key)
    {
        var now = DateTime.UtcNow;
        lock (DedupeLock)
        {
            foreach (var expiredKey in recentPushes.Where(kv => now - kv.Value >= DedupeWindow).Select(kv => kv.Key).ToList())
            {
                recentPushes.Remove(expiredKey);
            }

            return recentPushes.TryAdd(key, now);
        }
    }

    /// <summary>Telegram-style HTML to Discord markdown.</summary>
    internal static string ToDiscordMarkdown(string text)
    {
        var s = Regex.Replace(text, TelegramLinkPattern, "[$2]($1)", RegexOptions.Singleline);
        s = s.Replace("<b>", "**").Replace("</b>", "**").Replace("<i>", "*").Replace("</i>", "*").Replace("<code>", "`").Replace("</code>", "`");
        return WebUtility.HtmlDecode(s);
    }

    private static string ToMessengerPlainText(string text)
    {
        var withLinks = Regex.Replace(text, TelegramLinkPattern, link =>
        {
            var href = link.Groups[1].Value;
            var label = link.Groups[2].Value;
            return Uri.TryCreate(WebUtility.HtmlDecode(href), UriKind.Absolute, out var linkUri)
                && linkUri.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(linkUri.UserInfo)
                    ? $"{label} ({href})"
                    : label;
        }, RegexOptions.Singleline);
        var withLineBreaks = Regex.Replace(withLinks, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        var plain = Regex.Replace(withLineBreaks, @"</?(?:b|i|u|s|strong|em|code|pre)>", "", RegexOptions.IgnoreCase);
        return WebUtility.HtmlDecode(plain).Trim();
    }

    public Task SendNotificationAsync(string title, string message, string type = "info", CancellationToken ct = default)
    {
        return SendNotificationAsync(title, message, type, null, ct);
    }

    public async Task SendNotificationAsync(string title, string message, string type, List<NotificationButtonRow>? buttons, CancellationToken ct = default)
    {
        _logger.LogInformation("Notification [{Type}] dispatched.", type);

        // 1. Broadcast via SignalR to all connected frontend clients
        try
        {
            await _hubContext.Clients.All.SendAsync("ReceiveNotification", new
            {
                title,
                message,
                type,
                timestamp = DateTime.UtcNow
            }, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to broadcast SignalR notification.");
        }

        // Routine events stay on the dashboard; the daily digest summarises them for Telegram/Discord.
        if (string.Equals(type, SilentType, StringComparison.OrdinalIgnoreCase)) return;
        var key = $"{type}|{title}|{message}";
        var sendLegacy = TryClaimPush(RecentExternalPushes, key);
        var messengerDelivery = SendMessengerAsync(key, type, title, message, ct);
        if (!sendLegacy)
        {
            await messengerDelivery;
            return;
        }

        // 2. Resolve Dynamic Settings from Database (if available) with fallback to env
        string? discordWebhook = _discordWebhookUrl;
        string? tgBotToken = _telegramBotToken;
        string? tgChatId = _telegramChatId;
        bool enableTelegram = true;
        bool enableDiscord = true;

        if (_configRepo != null)
        {
            try
            {
                var etConf = await _configRepo.FindOneAsync(c => c.Key == "EnableTelegram", ct);
                if (etConf != null && bool.TryParse(etConf.Value, out var et))
                    enableTelegram = et;

                var tTokenConf = await _configRepo.FindOneAsync(c => c.Key == "TelegramBotToken", ct);
                if (!string.IsNullOrWhiteSpace(tTokenConf?.Value))
                    tgBotToken = tTokenConf.Value;

                var tChatConf = await _configRepo.FindOneAsync(c => c.Key == "TelegramChatId", ct);
                if (!string.IsNullOrWhiteSpace(tChatConf?.Value))
                    tgChatId = tChatConf.Value;

                var edConf = await _configRepo.FindOneAsync(c => c.Key == "EnableDiscord", ct);
                if (edConf != null && bool.TryParse(edConf.Value, out var ed))
                    enableDiscord = ed;

                var dWebConf = await _configRepo.FindOneAsync(c => c.Key == "DiscordWebhookUrl", ct);
                if (!string.IsNullOrWhiteSpace(dWebConf?.Value))
                    discordWebhook = dWebConf.Value;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to load dynamic notification settings from AppConfiguration. Using defaults.");
            }
        }

        // 3. Discord Webhook Push (UC12 Multi-Channel Alerting)
        if (enableDiscord && !string.IsNullOrEmpty(discordWebhook))
        {
            try
            {
                var color = type switch
                {
                    "critical" => 15158332, // Red
                    "warning" => 15105570,  // Orange
                    _ => 3066993             // Green
                };

                var payload = new
                {
                    username = "G-Ops Hub Alert Bot",
                    embeds = new[]
                    {
                        new
                        {
                            title = title,
                            description = ToDiscordMarkdown(message),
                            color = color,
                            timestamp = DateTime.UtcNow.ToString("o")
                        }
                    }
                };

                var json = JsonSerializer.Serialize(payload);
                var content = new StringContent(json, Encoding.UTF8, "application/json");
                using var response = await _httpClient.PostAsync(discordWebhook, content, ct);
                if (!response.IsSuccessStatusCode)
                    _logger.LogWarning("Discord notification was rejected ({StatusCode}).", (int)response.StatusCode);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send Discord webhook notification.");
            }
        }

        // 4. Telegram Bot Push (Multi-Channel Alerting - Background Real-Time)
        if (enableTelegram && !string.IsNullOrEmpty(tgBotToken) && !string.IsNullOrEmpty(tgChatId))
        {
            try
            {
                var icon = type switch
                {
                    "critical" => "🚨",
                    "warning" => "⚠️",
                    _ => "ℹ️"
                };

                var formattedMessage = message.Contains("<b>") || message.Contains("<i>") || message.Contains("<code>") || message.Contains("<a ")
                    ? message
                    : System.Net.WebUtility.HtmlEncode(message);

                var telegramText = $"{icon} <b>{System.Net.WebUtility.HtmlEncode(title)}</b>\n\n{formattedMessage}\n\n<i>G-Ops Hub • {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC</i>";

                object payload;
                if (buttons != null && buttons.Count > 0)
                {
                    var inlineKeyboard = buttons.Select(row => row.Select(b => new
                    {
                        text = b.Text,
                        callback_data = b.CallbackData
                    }).ToList()).ToList();

                    payload = new
                    {
                        chat_id = tgChatId,
                        text = telegramText,
                        parse_mode = "HTML",
                        reply_markup = new
                        {
                            inline_keyboard = inlineKeyboard
                        }
                    };
                }
                else
                {
                    payload = new
                    {
                        chat_id = tgChatId,
                        text = telegramText,
                        parse_mode = "HTML"
                    };
                }

                var json = JsonSerializer.Serialize(payload);
                var content = new StringContent(json, Encoding.UTF8, "application/json");
                var tgUrl = $"https://api.telegram.org/bot{tgBotToken}/sendMessage";
                using var response = await _httpClient.PostAsync(tgUrl, content, ct);
                if (!response.IsSuccessStatusCode)
                    _logger.LogWarning("Telegram notification was rejected ({StatusCode}).", (int)response.StatusCode);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send Telegram notification.");
            }
        }

        await messengerDelivery;
    }

    private async Task SendMessengerAsync(string key, string type, string title, string message, CancellationToken ct)
    {
        if (_messengerEndpoint == null || _messengerDashboard == null) return;
        if (!TryClaimPush(RecentMessengerPushes, key)) return;

        var alertType = type.ToLowerInvariant() switch
        {
            "warning" => "warning",
            "critical" => "critical",
            _ => "info"
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, _messengerEndpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _messengerSecret);
        var eventId = Guid.NewGuid();
        request.Content = JsonContent.Create(new
        {
            eventId,
            type = alertType,
            url = _messengerDashboard.AbsoluteUri,
            title = ToMessengerPlainText(title),
            message = ToMessengerPlainText(message)
        });
        try
        {
            using var response = await _messengerClient.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Messenger relay rejected alert {EventId} (HTTP {StatusCode}).", eventId, (int)response.StatusCode);
                return;
            }

            var relay = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
            var outcome = relay.ValueKind == JsonValueKind.Object
                && relay.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.String
                ? status.GetString()
                : null;
            if (outcome == "outside_window")
            {
                // The bot skipped this alert before calling Meta. A rerun can try Messenger again.
                lock (DedupeLock)
                    RecentMessengerPushes.Remove(key);
            }

            _logger.LogInformation("Messenger relay outcome for alert {EventId}: {Outcome}.", eventId,
                outcome is "sent" or "duplicate" or "outside_window" ? outcome : "unknown");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning("Messenger relay request for alert {EventId} failed ({FailureType}).", eventId, ex.GetType().Name);
        }
    }
}
