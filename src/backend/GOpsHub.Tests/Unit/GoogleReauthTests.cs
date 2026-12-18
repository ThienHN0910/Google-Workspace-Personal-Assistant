using System.Linq.Expressions;
using FluentAssertions;
using GOpsHub.API.Controllers;
using GOpsHub.Application.Common;
using GOpsHub.Application.Common.Interfaces;
using GOpsHub.Application.Features.EmailOps;
using GOpsHub.Domain.Entities;
using GOpsHub.Domain.Interfaces;
using GOpsHub.Infrastructure.GoogleApis;
using GOpsHub.Infrastructure.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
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
    public void GoogleRedirect_BindsOpaqueStateToBrowser()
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

        var firstRedirect = (RedirectResult)controller.GoogleRedirect("https://evil.example/steal");
        var continuation = new Uri(firstRedirect.Url);
        continuation.Host.Should().Be("gwpa.thienhn.io.vn");
        continuation.AbsolutePath.Should().Be("/api/v1/auth/google-continue");
        controller.Response.Headers.SetCookie.ToString().Should().BeEmpty();

        controller.GoogleContinue(QueryHelpers.ParseQuery(continuation.Query)["returnUrl"].ToString());
        capturedState.Should().MatchRegex("^[A-F0-9]{64}$");
        controller.Response.Headers.SetCookie.ToString().Should().Contain(capturedState!)
            .And.Contain("httponly").And.Contain("secure").And.Contain("samesite=lax");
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

        controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext
        {
            HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext()
        };
        var result = await controller.GoogleCallback(
            code: "dummy",
            state: "https://evil.example/phish",
            error: "access_denied",
            CancellationToken.None) as Microsoft.AspNetCore.Mvc.RedirectResult;

        result.Should().NotBeNull();
        result!.Url.Should().StartWith("https://gwpa.thienhn.io.vn/login?error=");
    }

    [Fact]
    public void GoogleAuthorizationUrl_RequestsIdentityAndOfflineWorkspaceAccessTogether()
    {
        var config = new ConfigurationBuilder().Build();
        var service = new GoogleTokenService(config, Substitute.For<ILogger<GoogleTokenService>>());
        const string callback = "https://gopshub.example/api/v1/auth/google-callback";
        var connect = QueryHelpers.ParseQuery(new Uri(service.GetAuthorizationUrl(callback, "test-state")).Query);

        connect["access_type"].ToString().Should().Be("offline");
        connect["prompt"].ToString().Should().Be("consent");
        connect["scope"].ToString().Split(' ').Should().Contain([
            "openid", "email", "profile", "https://www.googleapis.com/auth/drive",
            "https://www.googleapis.com/auth/gmail.modify"
        ]);
    }

    [Theory]
    [InlineData(false, "new-refresh", false, false)]
    [InlineData(true, null, true, false)]
    [InlineData(true, null, false, false)]
    [InlineData(true, null, false, true)]
    [InlineData(true, "new-refresh", true, true)]
    public async Task GoogleCallback_SignsInAndUpdatesWorkspaceCredentialsTogether(
        bool hasScopes, string? refreshToken, bool requiresReauth, bool keyRotated)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["FRONTEND_URL"] = "https://gopshub.example",
            ["ADMIN_EMAIL"] = "owner@example.com"
        }).Build();
        var tokens = Substitute.For<IGoogleTokenService>();
        var googleUrl = "https://accounts.google.com/o/oauth2/v2/auth?state=";
        tokens.GetAuthorizationUrl(Arg.Any<string>(), Arg.Any<string>())
            .Returns(call => googleUrl + call.ArgAt<string>(1));
        tokens.ExchangeCodeAsync("authorization-code", Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new GoogleTokenResult
            {
                AccessToken = "new-access",
                RefreshToken = refreshToken,
                HasWorkspaceScopes = hasScopes,
                ExpiresInSeconds = 3600
            });
        var user = new AdminUser
        {
            Email = "owner@example.com",
            GoogleId = "owner-sub",
            GoogleAccessToken = "existing-access",
            GoogleRefreshToken = "existing-refresh",
            GoogleReauthRequired = requiresReauth
        };
        var repository = Substitute.For<IRepository<AdminUser>>();
        repository.FindOneAsync(Arg.Any<Expression<Func<AdminUser, bool>>>(), Arg.Any<CancellationToken>()).Returns(user);
        var jwt = Substitute.For<IJwtService>();
        jwt.GenerateToken(user).Returns("session-jwt");
        var encryption = Substitute.For<ITokenEncryptionService>();
        encryption.Encrypt(Arg.Any<string>()).Returns(call => $"encrypted-{call.Arg<string>()}");
        encryption.Decrypt("existing-refresh").Returns(_ => keyRotated
            ? throw new System.Security.Cryptography.CryptographicException()
            : "usable-refresh");
        using var google = new HttpClient(new VerifiedGoogleUserInfoHandler());
        var controller = new AuthController(Substitute.For<GOpsHub.Application.Common.CQRS.IDispatcher>(),
            tokens, repository, jwt, encryption, config, httpClient: google)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var start = (RedirectResult)controller.GoogleContinue(null);
        var state = QueryHelpers.ParseQuery(new Uri(start.Url).Query)["state"].ToString();
        controller.Request.Headers.Cookie = "gwpa_google_oauth=" + state;
        var result = (RedirectResult)await controller.GoogleCallback("authorization-code", state, null, CancellationToken.None);

        var connected = hasScopes && (refreshToken != null || (!requiresReauth && !keyRotated));
        user.GoogleAccessToken.Should().Be(connected ? "encrypted-new-access" : "existing-access");
        user.GoogleRefreshToken.Should().Be(connected && refreshToken != null ? "encrypted-new-refresh" : "existing-refresh");
        user.GoogleReauthRequired.Should().Be(!connected && requiresReauth);
        await repository.Received(connected ? 1 : 0).UpdateAsync(user, Arg.Any<CancellationToken>());
        result.Url.Should().StartWith(connected
            ? "https://gopshub.example/login?code="
            : "https://gopshub.example/login?error=");

        var replay = (RedirectResult)await controller.GoogleCallback("authorization-code", state, null, CancellationToken.None);
        replay.Url.Should().StartWith("https://gopshub.example/login?error=");
        await tokens.Received(1).ExchangeCodeAsync("authorization-code", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    private sealed class VerifiedGoogleUserInfoHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"email":"owner@example.com","email_verified":true,"sub":"owner-sub","name":"Owner"}
                    """)
            });
    }
}
