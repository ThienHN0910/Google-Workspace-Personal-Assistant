using System.Linq.Expressions;
using FluentAssertions;
using Google.Apis.Auth.OAuth2;
using GOpsHub.Application.Common.Interfaces;
using GOpsHub.Application.Features.Notifications;
using GOpsHub.Domain.Entities;
using GOpsHub.Domain.Interfaces;
using GOpsHub.Infrastructure.GoogleApis;
using GOpsHub.Infrastructure.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace GOpsHub.Tests.Unit;

public class GoogleConnectionMonitorTests
{
    private static IConfiguration BuildConfig(string frontendUrl = "https://gwpa.thienhn.io.vn", string backendUrl = "http://thienhn-gwpa.runasp.net")
        => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ADMIN_EMAIL"] = "admin@example.com",
            ["FRONTEND_URL"] = frontendUrl,
            ["BACKEND_URL"] = backendUrl
        }).Build();

    [Fact]
    public async Task EnsureHealthyAsync_WhenAdminNotInitialized_ReturnsFalseWithoutCriticalAlert()
    {
        var userRepo = Substitute.For<IRepository<AdminUser>>();
        userRepo.FindOneAsync(Arg.Any<Expression<Func<AdminUser, bool>>>(), Arg.Any<CancellationToken>())
            .Returns((AdminUser?)null);
        var notifications = Substitute.For<INotificationService>();
        var monitor = new GoogleConnectionMonitor(
            userRepo,
            Substitute.For<IAdminGoogleCredentialProvider>(),
            notifications,
            BuildConfig(),
            Substitute.For<ILogger<GoogleConnectionMonitor>>());

        var healthy = await monitor.EnsureHealthyAsync();

        healthy.Should().BeFalse();
        await notifications.DidNotReceiveWithAnyArgs().SendNotificationAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task EnsureHealthyAsync_WhenReauthRequired_AlertsAtMostOncePer20Hours_WithHttpsProxyLink()
    {
        var user = new AdminUser
        {
            Email = "admin@example.com",
            GoogleRefreshToken = "enc-refresh",
            GoogleReauthRequired = true,
            GoogleAuthError = "invalid_grant"
        };
        var userRepo = Substitute.For<IRepository<AdminUser>>();
        userRepo.FindOneAsync(Arg.Any<Expression<Func<AdminUser, bool>>>(), Arg.Any<CancellationToken>())
            .Returns(user);
        var notifications = Substitute.For<INotificationService>();
        var monitor = new GoogleConnectionMonitor(
            userRepo,
            Substitute.For<IAdminGoogleCredentialProvider>(),
            notifications,
            BuildConfig(),
            Substitute.For<ILogger<GoogleConnectionMonitor>>());

        (await monitor.EnsureHealthyAsync()).Should().BeFalse();
        (await monitor.EnsureHealthyAsync()).Should().BeFalse();

        await notifications.Received(1).SendNotificationAsync(
            Arg.Is<string>(t => t.Contains("Google")),
            Arg.Is<string>(m => m.Contains("https://gwpa.thienhn.io.vn/api/v1/auth/google-redirect?returnUrl=")),
            "critical",
            Arg.Any<CancellationToken>());
        await userRepo.Received(1).UpdateAsync(user, Arg.Any<CancellationToken>());
        user.GoogleAuthAlertedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task VerifyAsync_WhenAlertedMoreThan20HoursAgo_AlertsAgain()
    {
        var user = new AdminUser
        {
            Email = "admin@example.com",
            GoogleAccessToken = "enc-access",
            GoogleRefreshToken = "enc-refresh",
            GoogleReauthRequired = true,
            GoogleAuthError = "invalid_grant",
            GoogleAuthAlertedAt = DateTime.UtcNow.AddHours(-21)
        };
        var userRepo = Substitute.For<IRepository<AdminUser>>();
        userRepo.FindOneAsync(Arg.Any<Expression<Func<AdminUser, bool>>>(), Arg.Any<CancellationToken>())
            .Returns(user);
        var credentials = Substitute.For<IAdminGoogleCredentialProvider>();
        credentials.GetCredentialAsync("DailyTokenCheck", true, Arg.Any<CancellationToken>())
            .Returns((GoogleCredential?)null);
        var notifications = Substitute.For<INotificationService>();
        var monitor = new GoogleConnectionMonitor(
            userRepo,
            credentials,
            notifications,
            BuildConfig(),
            Substitute.For<ILogger<GoogleConnectionMonitor>>());

        var health = await monitor.VerifyAsync();

        health.IsConnected.Should().BeFalse();
        health.ReauthRequired.Should().BeTrue();
        await notifications.Received(1).SendNotificationAsync(
            Arg.Any<string>(), Arg.Any<string>(), "critical", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task VerifyAsync_WhenCredentialRefreshes_DoesNotAlertAndReturnsConnected()
    {
        var user = new AdminUser
        {
            Email = "admin@example.com",
            GoogleAccessToken = "enc-access",
            GoogleRefreshToken = "enc-refresh",
            GoogleReauthRequired = false,
            GoogleTokenExpiresAt = DateTime.UtcNow.AddHours(1)
        };
        var userRepo = Substitute.For<IRepository<AdminUser>>();
        userRepo.FindOneAsync(Arg.Any<Expression<Func<AdminUser, bool>>>(), Arg.Any<CancellationToken>())
            .Returns(user);
        var credentials = Substitute.For<IAdminGoogleCredentialProvider>();
        credentials.GetCredentialAsync("DailyTokenCheck", true, Arg.Any<CancellationToken>())
            .Returns(GoogleCredential.FromAccessToken("fresh"));
        var notifications = Substitute.For<INotificationService>();
        var monitor = new GoogleConnectionMonitor(
            userRepo,
            credentials,
            notifications,
            BuildConfig(),
            Substitute.For<ILogger<GoogleConnectionMonitor>>());

        var health = await monitor.VerifyAsync();

        health.IsConnected.Should().BeTrue();
        await notifications.DidNotReceiveWithAnyArgs().SendNotificationAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task GoogleTokenHealthJob_RunAsync_InvokesMonitorVerify()
    {
        var monitor = Substitute.For<IGoogleConnectionMonitor>();
        monitor.VerifyAsync(Arg.Any<CancellationToken>())
            .Returns(new GoogleConnectionHealth { IsConnected = true, TokenExpiresAt = DateTime.UtcNow.AddHours(1) });
        var job = new GoogleTokenHealthJob(monitor, Substitute.For<ILogger<GoogleTokenHealthJob>>());

        await job.RunAsync();

        await monitor.Received(1).VerifyAsync(Arg.Any<CancellationToken>());
    }
}
