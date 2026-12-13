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

public class DbMaintenanceBackgroundJobTests
{
    [Fact]
    public async Task RunAsync_DeletesOnlyResolvedStaleRecordsOlderThan30Days_AndSendsSilentNotification()
    {
        var now = DateTime.UtcNow;
        var stale = now.AddDays(-35);
        var fresh = now.AddDays(-5);

        var drafts = new List<AIDraft>
        {
            new() { Id = "d-stale-sent", Status = DraftStatus.Sent, ProcessedAt = stale, UpdatedAt = stale },
            new() { Id = "d-stale-pending", Status = DraftStatus.Pending, ProcessedAt = null, UpdatedAt = stale },
            new() { Id = "d-fresh-sent", Status = DraftStatus.Rejected, ProcessedAt = fresh, UpdatedAt = fresh }
        };
        var reviews = new List<CleanupReview>
        {
            new() { Id = "r-stale-trashed", Status = CleanupReviewStatus.Trashed, UpdatedAt = stale },
            new() { Id = "r-stale-pending", Status = CleanupReviewStatus.Pending, UpdatedAt = stale },
            new() { Id = "r-fresh-kept", Status = CleanupReviewStatus.Kept, UpdatedAt = fresh }
        };
        var schedules = new List<ExtractedSchedule>
        {
            new() { Id = "s-stale-confirmed", Status = ScheduleStatus.Confirmed, StartTime = stale },
            new() { Id = "s-stale-rejected", Status = ScheduleStatus.Rejected, StartTime = fresh, UpdatedAt = stale },
            new() { Id = "s-stale-pending", Status = ScheduleStatus.PendingConfirm, StartTime = stale },
            new() { Id = "s-fresh-confirmed", Status = ScheduleStatus.Confirmed, StartTime = fresh }
        };
        var alerts = new List<SecurityAlert>
        {
            new() { Id = "a-stale-resolved", IsResolved = true, ResolvedAt = stale, UpdatedAt = stale },
            new() { Id = "a-stale-open", IsResolved = false, ResolvedAt = null, UpdatedAt = stale },
            new() { Id = "a-fresh-resolved", IsResolved = true, ResolvedAt = fresh, UpdatedAt = fresh }
        };

        var draftRepo = MockRepo(drafts);
        var reviewRepo = MockRepo(reviews);
        var scheduleRepo = MockRepo(schedules);
        var alertRepo = MockRepo(alerts);
        var configRepo = Substitute.For<IRepository<AppConfiguration>>();
        var notifications = Substitute.For<INotificationService>();

        var job = new DbMaintenanceBackgroundJob(
            draftRepo,
            reviewRepo,
            scheduleRepo,
            alertRepo,
            configRepo,
            notifications,
            Substitute.For<ILogger<DbMaintenanceBackgroundJob>>());

        var res = await job.RunAsync();

        res.DraftsDeleted.Should().Be(1);
        res.ReviewsDeleted.Should().Be(1);
        res.SchedulesDeleted.Should().Be(2);
        res.AlertsDeleted.Should().Be(1);
        res.TotalDeleted.Should().Be(5);

        drafts.Select(x => x.Id).Should().BeEquivalentTo(new[] { "d-stale-pending", "d-fresh-sent" });
        reviews.Select(x => x.Id).Should().BeEquivalentTo(new[] { "r-stale-pending", "r-fresh-kept" });
        schedules.Select(x => x.Id).Should().BeEquivalentTo(new[] { "s-stale-pending", "s-fresh-confirmed" });
        alerts.Select(x => x.Id).Should().BeEquivalentTo(new[] { "a-stale-open", "a-fresh-resolved" });

        await notifications.Received(1).SendNotificationAsync(
            Arg.Any<string>(),
            Arg.Is<string>(m => m.Contains("5")),
            "silent",
            Arg.Any<CancellationToken>());
        await configRepo.Received(1).CreateAsync(
            Arg.Is<AppConfiguration>(c => c.Key == DbMaintenanceBackgroundJob.LastResultConfigKey),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DailyDigest_OnSunday_IncludesWeeklyDbMaintenanceSummary_WhenRanWithin24Hours()
    {
        // Sunday 2026-12-13 12:00 UTC = 19:00 VN
        var sundayUtc = new DateTime(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
        var ranAtUtc = sundayUtc.AddHours(-16); // Sunday 03:00 VN

        var configRepo = Substitute.For<IRepository<AppConfiguration>>();
        configRepo.FindOneAsync(Arg.Any<Expression<Func<AppConfiguration, bool>>>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                var pred = ci.ArgAt<Expression<Func<AppConfiguration, bool>>>(0).Compile();
                var candidate = new AppConfiguration
                {
                    Key = DbMaintenanceBackgroundJob.LastResultConfigKey,
                    Value = $"{ranAtUtc:O}|7|2|2|2|1"
                };
                return pred(candidate) ? candidate : null;
            });

        var usageTracker = Substitute.For<IAiUsageTracker>();
        usageTracker.GetCurrentMonthlyUsageAsync(Arg.Any<CancellationToken>())
            .Returns(new AiTokenUsageMonthly { TotalTokens = 1000 });

        var monitor = Substitute.For<IGoogleConnectionMonitor>();
        monitor.GetStatusAsync(Arg.Any<CancellationToken>())
            .Returns(new GoogleConnectionHealth { IsConnected = true });

        var cleanupRepo = Substitute.For<IRepository<CleanupLog>>();
        cleanupRepo.FindAsync(Arg.Any<Expression<Func<CleanupLog, bool>>>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<CleanupLog>());
        var txRepo = Substitute.For<IRepository<Transaction>>();
        txRepo.FindAsync(Arg.Any<Expression<Func<Transaction, bool>>>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<Transaction>());

        var digest = new DailyDigestJob(
            cleanupRepo,
            Substitute.For<IRepository<EmailActionLog>>(),
            Substitute.For<IRepository<CleanupReview>>(),
            txRepo,
            Substitute.For<IRepository<SecurityAlert>>(),
            Substitute.For<IRepository<AIDraft>>(),
            Substitute.For<IRepository<ExtractedSchedule>>(),
            configRepo,
            usageTracker,
            monitor,
            Substitute.For<INotificationService>(),
            Substitute.For<ILogger<DailyDigestJob>>());

        var (_, body) = await digest.BuildAsync(sundayUtc, CancellationToken.None);

        body.Should().Contain("Dọn DB tuần");
        body.Should().Contain("7");
    }

    private static IRepository<T> MockRepo<T>(List<T> store) where T : GOpsHub.Domain.Common.BaseEntity
    {
        var repo = Substitute.For<IRepository<T>>();
        repo.CountAsync(Arg.Any<Expression<Func<T, bool>>?>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                var pred = ci.ArgAt<Expression<Func<T, bool>>?>(0);
                return pred == null ? store.Count : store.Count(pred.Compile());
            });
        repo.DeleteManyAsync(Arg.Any<Expression<Func<T, bool>>>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask)
            .AndDoes(ci =>
            {
                var pred = ci.ArgAt<Expression<Func<T, bool>>>(0).Compile();
                store.RemoveAll(item => pred(item));
            });
        return repo;
    }
}
