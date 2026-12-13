using System.Net;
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
        public List<(Uri? Url, string Body)> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content != null ? await request.Content.ReadAsStringAsync(cancellationToken) : string.Empty;
            Requests.Add((request.RequestUri, body));
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private static (NotificationService Service, IClientProxy ClientProxy, RecordingHttpHandler Http) CreateService()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Alerting:DiscordWebhookUrl"] = "https://discord.example/webhook",
            ["Telegram:BotToken"] = "bot-token",
            ["Telegram:ChatId"] = "12345"
        }).Build();

        var clientProxy = Substitute.For<IClientProxy>();
        var clients = Substitute.For<IHubClients>();
        clients.All.Returns(clientProxy);
        var hub = Substitute.For<IHubContext<NotificationHub>>();
        hub.Clients.Returns(clients);

        var http = new RecordingHttpHandler();
        var service = new NotificationService(
            config,
            Substitute.For<ILogger<NotificationService>>(),
            hub,
            configRepo: null,
            httpMessageHandler: http);

        return (service, clientProxy, http);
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
