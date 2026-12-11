using System.Linq.Expressions;
using FluentAssertions;
using GOpsHub.Application.Common.Interfaces;
using GOpsHub.Application.Features.Scheduling;
using GOpsHub.Domain.Entities;
using GOpsHub.Domain.Enums;
using GOpsHub.Domain.Interfaces;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace GOpsHub.Tests.Unit;

public class ScheduleCommandHandlerTests
{
    private readonly IRepository<ExtractedSchedule> _scheduleRepo = Substitute.For<IRepository<ExtractedSchedule>>();

    [Fact]
    public async Task DeleteExtractedScheduleCommandHandler_ShouldDeleteSchedule_WhenExists()
    {
        // Arrange
        var scheduleId = "sched-123";
        var existing = new ExtractedSchedule
        {
            Id = scheduleId,
            Title = "Interview with Google",
            Status = ScheduleStatus.PendingConfirm
        };

        _scheduleRepo.GetByIdAsync(scheduleId, Arg.Any<CancellationToken>()).Returns(existing);

        var handler = new DeleteExtractedScheduleCommandHandler(_scheduleRepo);
        var command = new DeleteExtractedScheduleCommand(scheduleId);

        // Act
        var result = await handler.HandleAsync(command);

        // Assert
        result.Should().BeTrue();
        await _scheduleRepo.Received(1).DeleteAsync(scheduleId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteExtractedScheduleCommandHandler_ShouldThrowKeyNotFoundException_WhenNotExists()
    {
        // Arrange
        var scheduleId = "sched-non-existent";
        _scheduleRepo.GetByIdAsync(scheduleId, Arg.Any<CancellationToken>()).Returns((ExtractedSchedule?)null);

        var handler = new DeleteExtractedScheduleCommandHandler(_scheduleRepo);
        var command = new DeleteExtractedScheduleCommand(scheduleId);

        // Act
        var act = async () => await handler.HandleAsync(command);

        // Assert
        await act.Should().ThrowAsync<KeyNotFoundException>()
            .WithMessage($"*{scheduleId}*");
        await _scheduleRepo.DidNotReceive().DeleteAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RejectAllPendingSchedulesCommandHandler_DeletesOnlyPending_AndReturnsCount()
    {
        var items = new List<ExtractedSchedule>
        {
            new() { Id = "1", Status = ScheduleStatus.PendingConfirm },
            new() { Id = "2", Status = ScheduleStatus.PendingConfirm },
            new() { Id = "3", Status = ScheduleStatus.Confirmed }
        };

        _scheduleRepo.FindAsync(Arg.Any<Expression<Func<ExtractedSchedule, bool>>>(), Arg.Any<CancellationToken>())
            .Returns(ci => items.Where(ci.ArgAt<Expression<Func<ExtractedSchedule, bool>>>(0).Compile()).ToList());

        var handler = new RejectAllPendingSchedulesCommandHandler(_scheduleRepo);
        var deleted = await handler.HandleAsync(new RejectAllPendingSchedulesCommand());

        deleted.Should().Be(2);
        await _scheduleRepo.Received(1).DeleteManyAsync(Arg.Any<Expression<Func<ExtractedSchedule, bool>>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CalendarScheduleBackgroundJob_GmailQueryExcludesPromotionsSocialUpdates()
    {
        var gmail = Substitute.For<IGmailService>();
        gmail.GetEmailsAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<EmailMessage>());

        var job = new CalendarScheduleBackgroundJob(
            _scheduleRepo,
            gmail,
            Substitute.For<IAIService>(),
            Substitute.For<INotificationService>(),
            Substitute.For<ILogger<CalendarScheduleBackgroundJob>>());

        await job.RunScheduleExtractionAsync();

        await gmail.Received(1).GetEmailsAsync(
            Arg.Is<string>(q =>
                q.Contains("newer_than:30d") &&
                q.Contains("-category:promotions") &&
                q.Contains("-category:social") &&
                q.Contains("-category:updates")),
            15,
            Arg.Any<CancellationToken>());
    }
}
