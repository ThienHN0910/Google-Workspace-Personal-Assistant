using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using GOpsHub.Domain.Entities;
using GOpsHub.Domain.Interfaces;
using GOpsHub.Infrastructure.Alerting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace GOpsHub.Tests.Unit;

public class NotificationServiceTests
{
    private sealed class RecordingHttpHandler : HttpMessageHandler
    {
        public ConcurrentQueue<(Uri? Url, string Body, string? Authorization)> Requests { get; } = new();
        public Func<string?, Task>? BeforeResponse { get; init; }
        public Func<string?, HttpResponseMessage>? Response { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content != null ? await request.Content.ReadAsStringAsync(cancellationToken) : string.Empty;
            Requests.Enqueue((request.RequestUri, body, request.Headers.Authorization?.ToString()));
            if (BeforeResponse != null) await BeforeResponse(request.RequestUri?.Host);
            return Response?.Invoke(request.RequestUri?.Host) ?? new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = request.RequestUri?.Host == "bot.example" ? JsonContent.Create(new { status = "sent" }) : null
            };
        }
    }

    [Fact]
    public async Task SendNotificationAsync_RerunAfterMessengerWindowOpens_OnlyRetriesMessenger()
    {
        var attempts = 0;
        var handler = new RecordingHttpHandler
        {
            Response = host => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = host == "bot.example"
                    ? JsonContent.Create(new { status = ++attempts == 1 ? "outside_window" : "sent" })
                    : null
            }
        };
        var (service, _, _) = CreateService(enableMessenger: true, handler: handler);
        var title = $"Daily digest {Guid.NewGuid():N}";

        await service.SendNotificationAsync(title, "Unchanged digest");
        await service.SendNotificationAsync(title, "Unchanged digest");
        await service.SendNotificationAsync(title, "Unchanged digest");

        handler.Requests.Count(r => r.Url?.Host == "bot.example").Should().Be(2);
        handler.Requests.Count(r => r.Url?.Host == "discord.example").Should().Be(1);
        handler.Requests.Count(r => r.Url?.Host == "api.telegram.org").Should().Be(1);
    }

    private static (NotificationService Service, IClientProxy ClientProxy, RecordingHttpHandler Http) CreateService(
        bool enableMessenger = false, RecordingHttpHandler? handler = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Alerting:DiscordWebhookUrl"] = "https://discord.example/webhook",
            ["Telegram:BotToken"] = "bot-token",
            ["Telegram:ChatId"] = "12345",
            ["Messenger:Enabled"] = enableMessenger.ToString(),
            ["Messenger:Endpoint"] = "https://bot.example/api/internal/gopshub/alerts",
            ["Messenger:SharedSecret"] = new string('x', 32),
            ["FRONTEND_URL"] = "https://gopshub.example"
        }).Build();

        var clientProxy = Substitute.For<IClientProxy>();
        var clients = Substitute.For<IHubClients>();
        clients.All.Returns(clientProxy);
        var hub = Substitute.For<IHubContext<NotificationHub>>();
        hub.Clients.Returns(clients);

        var http = handler ?? new RecordingHttpHandler();
        var service = new NotificationService(
            config,
            Substitute.For<ILogger<NotificationService>>(),
            hub,
            configRepo: null,
            httpMessageHandler: http);

        return (service, clientProxy, http);
    }

    [Fact]
    public async Task SendNotificationAsync_MessengerStartsWhileDiscordIsPending()
    {
        var discordStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseDiscord = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var messengerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new RecordingHttpHandler
        {
            BeforeResponse = host =>
            {
                if (host == "discord.example")
                {
                    discordStarted.TrySetResult();
                    return releaseDiscord.Task;
                }
                if (host == "bot.example") messengerStarted.TrySetResult();
                return Task.CompletedTask;
            }
        };
        var (service, _, _) = CreateService(enableMessenger: true, handler: handler);
        var delivery = service.SendNotificationAsync($"Alert-{Guid.NewGuid():N}", "Notification", "warning");
        try
        {
            await discordStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
            await messengerStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally
        {
            releaseDiscord.TrySetResult();
            await delivery;
        }
    }

    [Fact]
    public async Task SendNotificationAsync_EnabledMessengerSendsPlainTextReportAndDashboardLink()
    {
        var (service, _, http) = CreateService(enableMessenger: true);
        var title = $"📊 Báo cáo {Guid.NewGuid():N}";
        const string body = "<b>💳 Tài chính</b>: chi <b>12,345 ₫</b><br/>" +
            "Email &amp; lịch: <a href=\"https://gopshub.example/calendar?view=week&amp;mode=compact\">Mở lịch</a>";
        await service.SendNotificationAsync(title, body, "warning");
        await service.SendNotificationAsync(title, body, "warning");
        await service.SendNotificationAsync("Routine activity", "Private note", "silent");

        var request = http.Requests.Single(r => r.Url!.Host == "bot.example");
        request.Authorization.Should().Be($"Bearer {new string('x', 32)}");
        using var payload = JsonDocument.Parse(request.Body);
        payload.RootElement.EnumerateObject().Select(p => p.Name).Should()
            .BeEquivalentTo(["eventId", "type", "url", "title", "message"]);
        payload.RootElement.GetProperty("eventId").GetGuid().Should().NotBeEmpty();
        payload.RootElement.GetProperty("type").GetString().Should().Be("warning");
        payload.RootElement.GetProperty("title").GetString().Should().Be(title);
        payload.RootElement.GetProperty("message").GetString().Should()
            .Be("💳 Tài chính: chi 12,345 ₫\nEmail & lịch: Mở lịch (https://gopshub.example/calendar?view=week&mode=compact)");
        payload.RootElement.GetProperty("url").GetString().Should().Be("https://gopshub.example/dashboard");
        http.Requests.Should().HaveCount(3);
    }

    [Fact]
    public async Task SendNotificationAsync_SilentType_BroadcastsSignalROnly_AndSkipsExternalChannels()
    {
        var (service, clientProxy, http) = CreateService();

        await service.SendNotificationAsync("Dọn DB", "Đã xóa 5 bản ghi", "silent");

        await clientProxy.Received(1).SendCoreAsync(
            "ReceiveNotification",
            Arg.Is<object?[]>(args => args.Length == 1),
            Arg.Any<CancellationToken>());
        http.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task SendNotificationAsync_DeduplicatesIdenticalExternalAlertsWithinWindow()
    {
        var (service, clientProxy, http) = CreateService();
        var title = $"Alert-{Guid.NewGuid():N}";
        var message = "Something broke";

        await service.SendNotificationAsync(title, message, "critical");
        await service.SendNotificationAsync(title, message, "critical");

        // SignalR fires both times, external channels (Discord + Telegram) only once
        await clientProxy.Received(2).SendCoreAsync("ReceiveNotification", Arg.Any<object?[]>(), Arg.Any<CancellationToken>());
        http.Requests.Should().HaveCount(2);
    }

    [Fact]
    public async Task SendNotificationAsync_ConvertsTelegramHtmlToDiscordMarkdown_AndKeepsTelegramHtml()
    {
        var (service, _, http) = CreateService();
        var title = $"Google-{Guid.NewGuid():N}";
        var message = "<b>🔑 Google</b>: <a href=\"https://gwpa.thienhn.io.vn/login\">đăng nhập</a> &amp; <code>invalid_grant</code>";

        await service.SendNotificationAsync(title, message, "warning");

        http.Requests.Should().HaveCount(2);

        var discordReq = http.Requests.Single(r => r.Url!.Host == "discord.example");
        using var discordDoc = JsonDocument.Parse(discordReq.Body);
        var desc = discordDoc.RootElement.GetProperty("embeds")[0].GetProperty("description").GetString();
        desc.Should().Be("**🔑 Google**: [đăng nhập](https://gwpa.thienhn.io.vn/login) & `invalid_grant`");

        var tgReq = http.Requests.Single(r => r.Url!.Host == "api.telegram.org");
        using var tgDoc = JsonDocument.Parse(tgReq.Body);
        tgDoc.RootElement.GetProperty("parse_mode").GetString().Should().Be("HTML");
        tgDoc.RootElement.GetProperty("text").GetString().Should().Contain("<a href=\"https://gwpa.thienhn.io.vn/login\">đăng nhập</a>");
    }
}
