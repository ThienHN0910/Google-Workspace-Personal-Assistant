using System.Linq.Expressions;
using FluentAssertions;
using GOpsHub.API.Controllers;
using GOpsHub.Application.Common;
using GOpsHub.Application.Common.Interfaces;
using GOpsHub.Application.Features.EmailOps;
using GOpsHub.Domain.Entities;
using GOpsHub.Domain.Interfaces;
using GOpsHub.Infrastructure.GoogleApis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace GOpsHub.Tests.Unit;

public class GoogleReauthTests
{
    [Fact]
    public void VietnamTime_StartOfToday_IsMidnightIctInUtc()
    {
        // 2026-12-12 01:30 UTC is 08:30 ICT on the 12th -> day started 2026-12-11 17:00 UTC
        VietnamTime.StartOfTodayUtc(new DateTime(2026, 12, 12, 1, 30, 0, DateTimeKind.Utc))
            .Should().Be(new DateTime(2026, 12, 11, 17, 0, 0, DateTimeKind.Utc));
        // 2026-12-11 18:00 UTC is already 01:00 ICT on the 12th
        VietnamTime.StartOfTodayUtc(new DateTime(2026, 12, 11, 18, 0, 0, DateTimeKind.Utc))
            .Should().Be(new DateTime(2026, 12, 11, 17, 0, 0, DateTimeKind.Utc));
    }

    [Theory]
    [InlineData("19:00", "0 19 * * *")]
    [InlineData("07:05", "5 7 * * *")]
    [InlineData("25:99", "0 19 * * *")]
    [InlineData("garbage", "0 19 * * *")]
    [InlineData(null, "0 19 * * *")]
    public void VietnamTime_DailyCron_FallsBackOnBadInput(string? input, string expected)
        => VietnamTime.DailyCron(input).Should().Be(expected);

    [Fact]
    public void VietnamTime_MonthRangeUtc_ComputesExactIctMonthBoundariesInUtc()
    {
        var (decStart, decEnd) = VietnamTime.MonthRangeUtc(2026, 12);
        decStart.Should().Be(new DateTime(2026, 11, 30, 17, 0, 0, DateTimeKind.Utc));
        decStart.Kind.Should().Be(DateTimeKind.Utc);
        decEnd.Should().Be(new DateTime(2026, 12, 31, 17, 0, 0, DateTimeKind.Utc));
        decEnd.Kind.Should().Be(DateTimeKind.Utc);

        // 2026-11-30 18:00 UTC is already 2026-12-01 01:00 ICT -> December 2026
        var (curStart, curEnd) = VietnamTime.CurrentMonthRangeUtc(new DateTime(2026, 11, 30, 18, 0, 0, DateTimeKind.Utc));
        curStart.Should().Be(decStart);
        curEnd.Should().Be(decEnd);
    }

    [Fact]
    public async Task InvalidGrant_MarksReauthRequired_AndStopsCallingGoogle()
    {
        var userRepo = Substitute.For<IRepository<AdminUser>>();
        var encryption = Substitute.For<ITokenEncryptionService>();
        var tokens = Substitute.For<IGoogleTokenService>();
        var config = Substitute.For<IConfiguration>();
        config["ADMIN_EMAIL"].Returns("admin@example.com");
        var user = new AdminUser
        {
            Email = "admin@example.com",
            GoogleAccessToken = "enc-access",
            GoogleRefreshToken = "enc-refresh",
            GoogleTokenExpiresAt = DateTime.UtcNow.AddMinutes(-5)
        };
        userRepo.FindOneAsync(Arg.Any<Expression<Func<AdminUser, bool>>>(), Arg.Any<CancellationToken>()).Returns(user);
        encryption.Decrypt("enc-access").Returns("access");
        encryption.Decrypt("enc-refresh").Returns("refresh");
        tokens.RefreshAccessTokenAsync("refresh", Arg.Any<CancellationToken>())
            .ThrowsAsync(new GoogleTokenInvalidException("invalid_grant"));
        var provider = new AdminGoogleCredentialProvider(userRepo, encryption, tokens, config,
            Substitute.For<ILogger<AdminGoogleCredentialProvider>>());

        (await provider.GetCredentialAsync("Gmail")).Should().BeNull();
        user.GoogleReauthRequired.Should().BeTrue();
        user.GoogleAuthErrorAt.Should().NotBeNull();

        // Second call must not hit Google again.
        (await provider.GetCredentialAsync("Gmail")).Should().BeNull();
        await tokens.Received(1).RefreshAccessTokenAsync("refresh", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SuccessfulForcedRefresh_ClearsReauthFlag()
    {
        var userRepo = Substitute.For<IRepository<AdminUser>>();
        var encryption = Substitute.For<ITokenEncryptionService>();
        var tokens = Substitute.For<IGoogleTokenService>();
        var config = Substitute.For<IConfiguration>();
        config["ADMIN_EMAIL"].Returns("admin@example.com");
        var user = new AdminUser
        {
            Email = "admin@example.com",
            GoogleAccessToken = "enc-access",
            GoogleRefreshToken = "enc-refresh",
            GoogleTokenExpiresAt = DateTime.UtcNow.AddHours(1),
            GoogleReauthRequired = true,
            GoogleAuthError = "invalid_grant",
            GoogleAuthErrorAt = DateTime.UtcNow.AddDays(-1)
        };
        userRepo.FindOneAsync(Arg.Any<Expression<Func<AdminUser, bool>>>(), Arg.Any<CancellationToken>()).Returns(user);
        encryption.Decrypt(Arg.Any<string>()).Returns("raw");
        encryption.Encrypt(Arg.Any<string>()).Returns("enc");
        tokens.RefreshAccessTokenAsync("raw", Arg.Any<CancellationToken>())
            .Returns(new GoogleTokenResult { AccessToken = "new", ExpiresInSeconds = 3600 });
        var provider = new AdminGoogleCredentialProvider(userRepo, encryption, tokens, config,
            Substitute.For<ILogger<AdminGoogleCredentialProvider>>());

        (await provider.GetCredentialAsync("DailyTokenCheck", forceRefresh: true)).Should().NotBeNull();
        user.GoogleReauthRequired.Should().BeFalse();
        user.GoogleAuthError.Should().BeNull();
    }

    [Fact]
    public async Task EmailCleanup_WhenGoogleNeedsReauth_SkipsWithoutTouchingGmail()
    {
        var gmail = Substitute.For<IGmailService>();
        var monitor = Substitute.For<IGoogleConnectionMonitor>();
        monitor.EnsureHealthyAsync(Arg.Any<CancellationToken>()).Returns(false);
        var job = new EmailCleanupBackgroundJob(
            Substitute.For<IRepository<CleanupRule>>(), Substitute.For<IRepository<CleanupLog>>(),
            Substitute.For<IRepository<EmailActionLog>>(), gmail, Substitute.For<IAIService>(),
            Substitute.For<IAiUsageTracker>(), Substitute.For<INotificationService>(),
            Substitute.For<ILogger<EmailCleanupBackgroundJob>>(), googleMonitor: monitor);

        var result = await job.RunAutoCleanupAsync();

        result.TotalProcessed.Should().Be(0);
        await gmail.DidNotReceiveWithAnyArgs().GetEmailsAsync(default!, default, default);
    }

    [Fact]
    public void ResolveOAuthRedirectUri_UsesHttpsFrontendProxy_WhenBackendIsHttpOnly()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["FRONTEND_URL"] = "https://gwpa.thienhn.io.vn",
            ["BACKEND_URL"] = "http://thienhn-gwpa.runasp.net",
            ["GOOGLE_REDIRECT_URI"] = "http://thienhn-gwpa.runasp.net/api/v1/auth/google-callback"
        }).Build();

        AuthController.ResolveOAuthRedirectUri(config)
            .Should().Be("https://gwpa.thienhn.io.vn/api/v1/auth/google-callback");
    }

    [Fact]
    public void ResolveOAuthRedirectUri_PreservesLocalhost_InDevelopment()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["FRONTEND_URL"] = "http://localhost:5173",
            ["BACKEND_URL"] = "http://localhost:5000",
            ["GOOGLE_REDIRECT_URI"] = "http://localhost:5000/api/v1/auth/google-callback"
        }).Build();

        AuthController.ResolveOAuthRedirectUri(config)
            .Should().Be("http://localhost:5000/api/v1/auth/google-callback");
    }

    [Fact]
    public void GoogleRedirect_IgnoresUntrustedReturnUrl_AndAllowsConfiguredFrontendOrLoopback()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["FRONTEND_URL"] = "https://gwpa.thienhn.io.vn",
            ["BACKEND_URL"] = "http://thienhn-gwpa.runasp.net"
        }).Build();

        var tokenService = Substitute.For<IGoogleTokenService>();
        string? capturedState = null;
        tokenService.GetAuthorizationUrl(Arg.Any<string>(), Arg.Do<string?>(s => capturedState = s))
            .Returns("https://accounts.google.com/o/oauth2/v2/auth");

        var controller = new AuthController(
            Substitute.For<GOpsHub.Application.Common.CQRS.IDispatcher>(),
            tokenService,
            Substitute.For<IRepository<AdminUser>>(),
            Substitute.For<IJwtService>(),
            Substitute.For<ITokenEncryptionService>(),
            config);
        controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext
        {
            HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext()
        };

        controller.GoogleRedirect("https://evil.example/steal");
        capturedState.Should().Be("https://gwpa.thienhn.io.vn");

        controller.GoogleRedirect("http://localhost:5173/dashboard");
        capturedState.Should().Be("http://localhost:5173");
    }

    [Fact]
    public async Task GoogleCallback_WithUntrustedStateError_RedirectsToConfiguredFrontendNotAttackerOrigin()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["FRONTEND_URL"] = "https://gwpa.thienhn.io.vn"
        }).Build();

        var controller = new AuthController(
            Substitute.For<GOpsHub.Application.Common.CQRS.IDispatcher>(),
            Substitute.For<IGoogleTokenService>(),
            Substitute.For<IRepository<AdminUser>>(),
            Substitute.For<IJwtService>(),
            Substitute.For<ITokenEncryptionService>(),
            config);

        var result = await controller.GoogleCallback(
            code: "dummy",
            state: "https://evil.example/phish",
            error: "access_denied",
            CancellationToken.None) as Microsoft.AspNetCore.Mvc.RedirectResult;

        result.Should().NotBeNull();
        result!.Url.Should().StartWith("https://gwpa.thienhn.io.vn/login?error=");
    }
}
