using System.Linq.Expressions;
using FluentAssertions;
using GOpsHub.Application.Common.Interfaces;
using GOpsHub.Application.Common.Models;
using GOpsHub.Application.Features.Notifications;
using GOpsHub.Domain.Entities;
using GOpsHub.Domain.Enums;
using GOpsHub.Domain.Interfaces;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace GOpsHub.Tests.Unit;

public class DailyDigestJobTests
{
    [Fact]
    public async Task BuildAsync_FiltersTransactionsByTransactionDateInTodayRange_AndSummarizesAllSections()
    {
        // 2026-12-12 12:00 UTC = 2026-12-12 19:00 VN (start of VN day = 2026-12-11 17:00 UTC)
        var utcNow = new DateTime(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);
        var startUtc = new DateTime(2026, 12, 11, 17, 0, 0, DateTimeKind.Utc);

        var cleanupLogs = new List<CleanupLog>
        {
            new() { ExecutedAt = startUtc.AddHours(2), TotalTrashed = 5 },
            new() { ExecutedAt = startUtc.AddMinutes(-5), TotalTrashed = 99 } // yesterday VN
        };

        var transactions = new List<Transaction>
        {
            // Late-synced email from yesterday VN: CreatedAt is today, TransactionDate is yesterday -> excluded
            new()
            {
                TransactionDate = startUtc.AddMinutes(-1),
                CreatedAt = startUtc.AddHours(3),
                TransactionType = TransactionType.Debit,
                Amount = 500_000m
            },
            // Today debit
            new()
            {
                TransactionDate = startUtc.AddHours(4),
                CreatedAt = startUtc.AddHours(4),
                TransactionType = TransactionType.Debit,
                Amount = 120_000m
            },
            // Today credit
            new()
            {
                TransactionDate = startUtc.AddHours(10),
                CreatedAt = startUtc.AddHours(10),
                TransactionType = TransactionType.Credit,
                Amount = 350_000m
            },
            // Next day VN boundary -> excluded
            new()
            {
                TransactionDate = startUtc.AddDays(1),
                CreatedAt = startUtc.AddHours(12),
                TransactionType = TransactionType.Credit,
                Amount = 999_000m
            }
        };

        var cleanupRepo = MockFindRepo(cleanupLogs);
        var actionRepo = Substitute.For<IRepository<EmailActionLog>>();
        actionRepo.CountAsync(Arg.Any<Expression<Func<EmailActionLog, bool>>?>(), Arg.Any<CancellationToken>()).Returns(2);
        var reviewRepo = Substitute.For<IRepository<CleanupReview>>();
        reviewRepo.CountAsync(Arg.Any<Expression<Func<CleanupReview, bool>>?>(), Arg.Any<CancellationToken>()).Returns(3);
        var txRepo = MockFindRepo(transactions);
        var alertRepo = Substitute.For<IRepository<SecurityAlert>>();
        alertRepo.CountAsync(Arg.Any<Expression<Func<SecurityAlert, bool>>?>(), Arg.Any<CancellationToken>()).Returns(1);
        var draftRepo = Substitute.For<IRepository<AIDraft>>();
        draftRepo.CountAsync(Arg.Any<Expression<Func<AIDraft, bool>>?>(), Arg.Any<CancellationToken>()).Returns(4);
        var scheduleRepo = Substitute.For<IRepository<ExtractedSchedule>>();
        scheduleRepo.CountAsync(Arg.Any<Expression<Func<ExtractedSchedule, bool>>?>(), Arg.Any<CancellationToken>()).Returns(2);

        var configRepo = Substitute.For<IRepository<AppConfiguration>>();
        var usageTracker = Substitute.For<IAiUsageTracker>();
        usageTracker.GetCurrentMonthlyUsageAsync(Arg.Any<CancellationToken>())
            .Returns(new AiTokenUsageMonthly { TotalTokens = 12_345 });

        var monitor = Substitute.For<IGoogleConnectionMonitor>();
        monitor.GetStatusAsync(Arg.Any<CancellationToken>())
            .Returns(new GoogleConnectionHealth
            {
                IsConnected = false,
                ReconnectUrl = "https://gwpa.thienhn.io.vn/api/v1/auth/google-redirect"
            });

        var job = new DailyDigestJob(
            cleanupRepo,
            actionRepo,
            reviewRepo,
            txRepo,
            alertRepo,
            draftRepo,
            scheduleRepo,
            configRepo,
            usageTracker,
            monitor,
            Substitute.For<INotificationService>(),
            Substitute.For<ILogger<DailyDigestJob>>());

        var (title, body) = await job.BuildAsync(utcNow, CancellationToken.None);

        title.Should().Contain("12/12/2026");
        body.Should().Contain("<b>5</b> thư vào Thùng rác");
        body.Should().Contain("<b>2</b> thư khẩn");
        body.Should().Contain("120,000 ₫").And.Contain("350,000 ₫").And.Contain("(2 giao dịch)");
        body.Should().NotContain("500,000").And.NotContain("999,000");
        body.Should().Contain("3 mail chờ duyệt dọn").And.Contain("4 bản nháp AI").And.Contain("2 lịch hẹn chờ xác nhận");
        body.Should().Contain("1 cảnh báo chưa xử lý");
        body.Should().Contain("12,345 token");
        body.Should().Contain("https://gwpa.thienhn.io.vn/api/v1/auth/google-redirect");
    }

    [Fact]
    public async Task RunAsync_WhenDisabled_SkipsNotification()
    {
        var configRepo = Substitute.For<IRepository<AppConfiguration>>();
        configRepo.FindOneAsync(Arg.Any<Expression<Func<AppConfiguration, bool>>>(), Arg.Any<CancellationToken>())
            .Returns(new AppConfiguration { Key = "DailyDigestEnabled", Value = "false" });
        var notifications = Substitute.For<INotificationService>();

        var job = CreateMinimalJob(configRepo, notifications);

        await job.RunAsync();

        await notifications.DidNotReceiveWithAnyArgs().SendNotificationAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task RunAsync_WhenEnabled_SendsInfoNotification()
    {
        var configRepo = Substitute.For<IRepository<AppConfiguration>>();
        var notifications = Substitute.For<INotificationService>();

        var job = CreateMinimalJob(configRepo, notifications);

        await job.RunAsync();

        await notifications.Received(1).SendNotificationAsync(
            Arg.Is<string>(t => t.Contains("Báo cáo ngày")),
            Arg.Any<string>(),
            "info",
            Arg.Any<CancellationToken>());
    }

    private static DailyDigestJob CreateMinimalJob(
        IRepository<AppConfiguration> configRepo,
        INotificationService notifications)
    {
        var usageTracker = Substitute.For<IAiUsageTracker>();
        usageTracker.GetCurrentMonthlyUsageAsync(Arg.Any<CancellationToken>())
            .Returns(new AiTokenUsageMonthly { TotalTokens = 0 });
        var monitor = Substitute.For<IGoogleConnectionMonitor>();
        monitor.GetStatusAsync(Arg.Any<CancellationToken>())
            .Returns(new GoogleConnectionHealth { IsConnected = true });

        return new DailyDigestJob(
            MockFindRepo(Array.Empty<CleanupLog>()),
            Substitute.For<IRepository<EmailActionLog>>(),
            Substitute.For<IRepository<CleanupReview>>(),
            MockFindRepo(Array.Empty<Transaction>()),
            Substitute.For<IRepository<SecurityAlert>>(),
            Substitute.For<IRepository<AIDraft>>(),
            Substitute.For<IRepository<ExtractedSchedule>>(),
            configRepo,
            usageTracker,
            monitor,
            notifications,
            Substitute.For<ILogger<DailyDigestJob>>());
    }

    private static IRepository<T> MockFindRepo<T>(IReadOnlyList<T> items) where T : GOpsHub.Domain.Common.BaseEntity
    {
        var repo = Substitute.For<IRepository<T>>();
        repo.FindAsync(Arg.Any<Expression<Func<T, bool>>>(), Arg.Any<CancellationToken>())
            .Returns(ci => items.Where(ci.ArgAt<Expression<Func<T, bool>>>(0).Compile()).ToList());
        return repo;
    }
}
