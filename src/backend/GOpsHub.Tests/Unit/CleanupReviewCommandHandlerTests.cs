using FluentAssertions;
using GOpsHub.Application.Common;
using GOpsHub.Application.Common.Interfaces;
using GOpsHub.Application.Features.EmailOps.Commands;
using GOpsHub.Domain.Entities;
using GOpsHub.Domain.Enums;
using GOpsHub.Domain.Interfaces;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace GOpsHub.Tests.Unit;

public class CleanupReviewCommandHandlerTests
{
    private readonly ICleanupReviewStore _store = Substitute.For<ICleanupReviewStore>();
    private readonly IRepository<CleanupFeedback> _feedback = Substitute.For<IRepository<CleanupFeedback>>();
    private readonly IRepository<EmailActionLog> _logs = Substitute.For<IRepository<EmailActionLog>>();
    private readonly IGmailService _gmail = Substitute.For<IGmailService>();

    private ResolveCleanupReviewCommandHandler Handler() => new(_store, _feedback, _logs, _gmail,
        Substitute.For<ILogger<ResolveCleanupReviewCommandHandler>>());

    [Fact]
    public async Task AReasonIsRequiredBeforeResolving()
    {
        var act = () => Handler().HandleAsync(new ResolveCleanupReviewCommand("r1", CleanupDecision.Trash, " "));
        await act.Should().ThrowAsync<ArgumentException>();
        await _gmail.DidNotReceive().TrashEmailAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ApprovedTrashMovesMessageAndRemembersReasonOnce()
    {
        var review = new CleanupReview { Id = "r1", EmailId = "m1", Sender = "news@example.com", Subject = "Digest", Status = CleanupReviewStatus.Pending };
        _store.GetByIdAsync("r1", Arg.Any<CancellationToken>()).Returns(review);
        _store.TryClaimTrashAsync("r1", Arg.Any<CancellationToken>()).Returns(true);
        _store.CompleteAsync("r1", CleanupReviewStatus.Trashed, "Never read it", Arg.Any<CancellationToken>())
            .Returns(review);

        await Handler().HandleAsync(new ResolveCleanupReviewCommand("r1", CleanupDecision.Trash, "Never read it"));

        await _gmail.Received(1).TrashEmailAsync("m1", Arg.Any<CancellationToken>());
        await _feedback.Received(1).CreateAsync(Arg.Is<CleanupFeedback>(f =>
            f.ReviewId == "r1" && f.Decision == CleanupDecision.Trash && f.Reason == "Never read it"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task KeepLeavesGmailUntouchedAndRemembersReason()
    {
        var review = new CleanupReview { Id = "r2", EmailId = "m2", Sender = "team@example.com", Status = CleanupReviewStatus.Pending };
        _store.GetByIdAsync("r2", Arg.Any<CancellationToken>()).Returns(review);
        _store.TryKeepAsync("r2", "Need team updates", Arg.Any<CancellationToken>()).Returns(true);

        await Handler().HandleAsync(new ResolveCleanupReviewCommand("r2", CleanupDecision.Keep, "Need team updates"));

        await _gmail.DidNotReceive().TrashEmailAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _feedback.Received(1).CreateAsync(Arg.Is<CleanupFeedback>(f => f.ReviewId == "r2" && f.Decision == CleanupDecision.Keep), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ARepeatedTrashRequestDoesNotCallGmailAgain()
    {
        var review = new CleanupReview { Id = "r3", EmailId = "m3", Status = CleanupReviewStatus.Trashed };
        _store.GetByIdAsync("r3", Arg.Any<CancellationToken>()).Returns(review);

        await Handler().HandleAsync(new ResolveCleanupReviewCommand("r3", CleanupDecision.Trash, "Repeat"));

        await _gmail.DidNotReceive().TrashEmailAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AStaleClaimForAnEmailDeletedOutsideTheAppCompletesAsTrashed()
    {
        var review = new CleanupReview { Id = "r5", EmailId = "m5", Status = CleanupReviewStatus.ProcessingTrash, UpdatedAt = DateTime.UtcNow.AddMinutes(-5) };
        _store.GetByIdAsync("r5", Arg.Any<CancellationToken>()).Returns(review);
        _store.TryClaimRecoveryAsync("r5", Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(true);
        _gmail.GetEmailByIdAsync("m5", Arg.Any<CancellationToken>()).Returns((EmailMessage?)null);
        _store.CompleteAsync("r5", CleanupReviewStatus.Trashed, "Gone", Arg.Any<CancellationToken>()).Returns(review);

        await Handler().HandleAsync(new ResolveCleanupReviewCommand("r5", CleanupDecision.Trash, "Gone"));

        await _gmail.DidNotReceive().TrashEmailAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _store.Received(1).CompleteAsync("r5", CleanupReviewStatus.Trashed, "Gone", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TrashWhileGoogleIsDisconnectedReleasesTheReviewForRetry()
    {
        var review = new CleanupReview { Id = "r6", EmailId = "m6", Status = CleanupReviewStatus.Pending };
        _store.GetByIdAsync("r6", Arg.Any<CancellationToken>()).Returns(review);
        _store.TryClaimTrashAsync("r6", Arg.Any<CancellationToken>()).Returns(true);
        _gmail.TrashEmailAsync("m6", Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new GoogleAccountNotConnectedException("Gmail")));

        var act = () => Handler().HandleAsync(new ResolveCleanupReviewCommand("r6", CleanupDecision.Trash, "Spam"));

        await act.Should().ThrowAsync<GoogleAccountNotConnectedException>();
        await _store.Received(1).CompleteAsync("r6", CleanupReviewStatus.Pending, "Spam", Arg.Any<CancellationToken>());
        await _store.DidNotReceive().CompleteAsync("r6", CleanupReviewStatus.Trashed, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AStaleProcessingClaimChecksGmailBeforeRetrying()
    {
        var review = new CleanupReview { Id = "r4", EmailId = "m4", Status = CleanupReviewStatus.ProcessingTrash, UpdatedAt = DateTime.UtcNow.AddMinutes(-5) };
        _store.GetByIdAsync("r4", Arg.Any<CancellationToken>()).Returns(review);
        _store.TryClaimRecoveryAsync("r4", Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(true);
        _gmail.GetEmailByIdAsync("m4", Arg.Any<CancellationToken>())
            .Returns(new EmailMessage { Id = "m4", Labels = new List<string> { "TRASH" } });
        _store.CompleteAsync("r4", CleanupReviewStatus.Trashed, "Old reason", Arg.Any<CancellationToken>()).Returns(review);

        await Handler().HandleAsync(new ResolveCleanupReviewCommand("r4", CleanupDecision.Trash, "Old reason"));

        await _gmail.DidNotReceive().TrashEmailAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _store.Received(1).CompleteAsync("r4", CleanupReviewStatus.Trashed, "Old reason", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ConcurrentStaleRecoveryCannotCallGmail()
    {
        var review = new CleanupReview { Id = "r-stale", EmailId = "m-stale",
            Status = CleanupReviewStatus.ProcessingTrash, UpdatedAt = DateTime.UtcNow.AddMinutes(-5) };
        _store.GetByIdAsync("r-stale", Arg.Any<CancellationToken>()).Returns(review);
        _store.TryClaimRecoveryAsync("r-stale", Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(false);

        await FluentActions.Invoking(() => Handler().HandleAsync(
            new ResolveCleanupReviewCommand("r-stale", CleanupDecision.Trash, "Retry")))
            .Should().ThrowAsync<InvalidOperationException>();

        await _gmail.DidNotReceiveWithAnyArgs().TrashEmailAsync(default!, default);
    }

    [Fact]
    public async Task GmailResponseFailsAfterTrashButVerifiedTrashIsNotRepeated()
    {
        var review = new CleanupReview { Id = "r5", EmailId = "m5", Status = CleanupReviewStatus.Pending };
        _store.GetByIdAsync("r5", Arg.Any<CancellationToken>()).Returns(review);
        _store.TryClaimTrashAsync("r5", Arg.Any<CancellationToken>()).Returns(true);
        _gmail.TrashEmailAsync("m5", Arg.Any<CancellationToken>()).Returns(Task.FromException(new IOException("Response lost")));
        _gmail.GetEmailByIdAsync("m5", Arg.Any<CancellationToken>())
            .Returns(new EmailMessage { Id = "m5", Labels = new List<string> { "TRASH" } });
        _store.CompleteAsync("r5", CleanupReviewStatus.Trashed, "Noise", Arg.Any<CancellationToken>()).Returns(review);

        await Handler().HandleAsync(new ResolveCleanupReviewCommand("r5", CleanupDecision.Trash, "Noise"));

        await _gmail.Received(1).TrashEmailAsync("m5", Arg.Any<CancellationToken>());
        await _store.DidNotReceive().CompleteAsync("r5", CleanupReviewStatus.Pending, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ConcurrentTrashClaimCannotRunGmailTwice()
    {
        var review = new CleanupReview { Id = "r6", EmailId = "m6", Status = CleanupReviewStatus.Pending };
        _store.GetByIdAsync("r6", Arg.Any<CancellationToken>()).Returns(review);
        _store.TryClaimTrashAsync("r6", Arg.Any<CancellationToken>()).Returns(false);

        var act = () => Handler().HandleAsync(new ResolveCleanupReviewCommand("r6", CleanupDecision.Trash, "Noise"));

        await act.Should().ThrowAsync<InvalidOperationException>();
        await _gmail.DidNotReceive().TrashEmailAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task KeptReviewCanSwitchToTrashAndUpdatesFeedback()
    {
        var review = new CleanupReview { Id = "r-kept", EmailId = "m-kept", Sender = "promo@example.com", Status = CleanupReviewStatus.Kept };
        var existingFeedback = new CleanupFeedback { Id = "fb-1", ReviewId = "r-kept", EmailId = "m-kept", Decision = CleanupDecision.Keep, Reason = "Old keep" };
        _store.GetByIdAsync("r-kept", Arg.Any<CancellationToken>()).Returns(review);
        _store.TryClaimTrashAsync("r-kept", Arg.Any<CancellationToken>()).Returns(true);
        _feedback.FindOneAsync(Arg.Any<System.Linq.Expressions.Expression<Func<CleanupFeedback, bool>>>(), Arg.Any<CancellationToken>())
            .Returns(existingFeedback);
        _store.CompleteAsync("r-kept", CleanupReviewStatus.Trashed, "Actually promo", Arg.Any<CancellationToken>()).Returns(review);

        await Handler().HandleAsync(new ResolveCleanupReviewCommand("r-kept", CleanupDecision.Trash, "Actually promo"));

        await _gmail.Received(1).TrashEmailAsync("m-kept", Arg.Any<CancellationToken>());
        await _feedback.Received(1).UpdateAsync(Arg.Is<CleanupFeedback>(f =>
            f.Decision == CleanupDecision.Trash && f.Reason == "Actually promo"), Arg.Any<CancellationToken>());
    }
}
