using GOpsHub.Application.Common;
using GOpsHub.Application.Common.CQRS;
using GOpsHub.Application.Common.Interfaces;
using GOpsHub.Domain.Entities;
using GOpsHub.Domain.Enums;
using GOpsHub.Domain.Interfaces;
using Microsoft.Extensions.Logging;

namespace GOpsHub.Application.Features.EmailOps.Commands;

public record ResolveCleanupReviewCommand(string ReviewId, CleanupDecision Decision, string Reason,
    List<string>? Tags = null) : ICommand<CleanupReview>;

public class ResolveCleanupReviewCommandHandler : ICommandHandler<ResolveCleanupReviewCommand, CleanupReview>
{
    private readonly ICleanupReviewStore _reviews;
    private readonly IRepository<CleanupFeedback> _feedback;
    private readonly IRepository<EmailActionLog> _logs;
    private readonly IGmailService _gmail;
    private readonly ILogger<ResolveCleanupReviewCommandHandler> _logger;
    private readonly IRepository<CleanupRule>? _rules;

    public ResolveCleanupReviewCommandHandler(ICleanupReviewStore reviews, IRepository<CleanupFeedback> feedback,
        IRepository<EmailActionLog> logs, IGmailService gmail, ILogger<ResolveCleanupReviewCommandHandler> logger,
        IRepository<CleanupRule>? rules = null)
    {
        _reviews = reviews;
        _feedback = feedback;
        _logs = logs;
        _gmail = gmail;
        _logger = logger;
        _rules = rules;
    }

    public async Task<CleanupReview> HandleAsync(ResolveCleanupReviewCommand command, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(command.Reason))
            throw new ArgumentException("A written reason is required.", nameof(command));
        if (!Enum.IsDefined(command.Decision))
            throw new ArgumentOutOfRangeException(nameof(command));

        var review = await _reviews.GetByIdAsync(command.ReviewId, ct)
            ?? throw new KeyNotFoundException($"Cleanup review {command.ReviewId} was not found.");
        var reason = command.Reason.Trim();

        if (command.Decision == CleanupDecision.Keep)
        {
            if (review.Status is CleanupReviewStatus.Pending or CleanupReviewStatus.Kept)
            {
                if (!await _reviews.TryKeepAsync(review.Id, reason, ct))
                    throw new InvalidOperationException("Review was resolved concurrently.");
            }
            else
                throw new InvalidOperationException("Review has a different decision.");

            await EnsureFeedbackAsync(review, CleanupDecision.Keep, reason, command.Tags, ct);
            await EnsureLogAsync(review, "Kept", reason, ct);
            return await _reviews.GetByIdAsync(review.Id, ct) ?? review;
        }

        if (review.Status == CleanupReviewStatus.Trashed)
            return review;

        if (review.Status is CleanupReviewStatus.Pending or CleanupReviewStatus.Kept)
        {
            var previousStatus = review.Status;
            if (!await _reviews.TryClaimTrashAsync(review.Id, ct))
                throw new InvalidOperationException("Review was claimed concurrently.");

            try
            {
                await _gmail.TrashEmailAsync(review.EmailId, ct);
            }
            catch (GoogleAccountNotConnectedException)
            {
                // Nothing happened in Gmail; release the claim back to previous status so the owner can retry.
                await _reviews.CompleteAsync(review.Id, previousStatus, reason, ct);
                throw;
            }
            catch (Exception ex)
            {
                var gmailMessage = await GetEmailOrReleaseAsync(review, previousStatus, reason, ct);
                if (gmailMessage == null)
                {
                    // The email was already deleted outside the app: the owner's intent is fulfilled.
                    _logger.LogInformation("Email {EmailId} no longer exists; completing review {ReviewId} as trashed", review.EmailId, review.Id);
                }
                else if (!gmailMessage.Labels.Contains("TRASH"))
                {
                    await _reviews.CompleteAsync(review.Id, previousStatus, reason, ct);
                    _logger.LogWarning(ex, "Could not confirm Trash for cleanup review {ReviewId}", review.Id);
                    throw;
                }
            }
        }
        else if (review.Status == CleanupReviewStatus.ProcessingTrash)
        {
            if (review.UpdatedAt > DateTime.UtcNow.AddMinutes(-1))
                throw new InvalidOperationException("Trash operation is still in progress.");
            if (!await _reviews.TryClaimRecoveryAsync(review.Id, DateTime.UtcNow.AddMinutes(-1), ct))
                throw new InvalidOperationException("Trash recovery was claimed concurrently.");

            var gmailMessage = await GetEmailOrReleaseAsync(review, CleanupReviewStatus.Pending, reason, ct);
            // null = already deleted outside the app, which also fulfils the Trash decision.
            if (gmailMessage != null && !gmailMessage.Labels.Contains("TRASH"))
                await _gmail.TrashEmailAsync(review.EmailId, ct);
        }
        else
            throw new InvalidOperationException("Review has a different decision.");

        var savedFeedback = await EnsureFeedbackAsync(review, CleanupDecision.Trash, reason, command.Tags, ct);
        if (review.ProposedRuleId != null && _rules != null)
        {
            var draft = await _rules.GetByIdAsync(review.ProposedRuleId, ct);
            if (draft is { ApprovalStatus: CleanupRuleApprovalStatus.Draft, SourceFeedbackId: null })
            {
                draft.SourceFeedbackId = savedFeedback.Id;
                await _rules.UpdateAsync(draft, ct);
            }
        }
        await EnsureLogAsync(review, "Trashed", reason, ct);
        return await _reviews.CompleteAsync(review.Id, CleanupReviewStatus.Trashed, reason, ct);
    }

    /// <summary>
    /// Reads the email's current Gmail state (null = no longer exists). If Google is not connected,
    /// the review is released back to Pending so it never stays stuck in ProcessingTrash.
    /// </summary>
    private async Task<EmailMessage?> GetEmailOrReleaseAsync(CleanupReview review, CleanupReviewStatus fallbackStatus, string reason, CancellationToken ct)
    {
        try
        {
            return await _gmail.GetEmailByIdAsync(review.EmailId, ct);
        }
        catch (GoogleAccountNotConnectedException)
        {
            await _reviews.CompleteAsync(review.Id, fallbackStatus, reason, ct);
            throw;
        }
    }

    private async Task<CleanupFeedback> EnsureFeedbackAsync(CleanupReview review, CleanupDecision decision, string reason,
        List<string>? tags, CancellationToken ct)
    {
        var existing = await _feedback.FindOneAsync(x => x.ReviewId == review.Id, ct);
        if (existing != null)
        {
            if (existing.Decision != decision || !string.Equals(existing.Reason, reason, StringComparison.Ordinal))
            {
                existing.Decision = decision;
                existing.Reason = reason;
                if (tags != null) existing.Tags = tags;
                existing.UpdatedAt = DateTime.UtcNow;
                await _feedback.UpdateAsync(existing, ct);
            }
            return existing;
        }
        var senderDomain = SubmitCleanupFeedbackCommandHandler.ExtractDomain(review.Sender);
        return await _feedback.CreateAsync(new CleanupFeedback
        {
            EmailId = review.EmailId,
            ReviewId = review.Id,
            Sender = review.Sender,
            SenderDomain = senderDomain,
            Subject = review.Subject,
            Snippet = review.Snippet,
            Decision = decision,
            Reason = reason,
            Tags = tags ?? new List<string>()
        }, ct);
    }

    private async Task EnsureLogAsync(CleanupReview review, string action, string reason, CancellationToken ct)
    {
        if (await _logs.FindOneAsync(x => x.EmailId == review.EmailId && x.SourceJob == "CleanupReview" && x.Action == action, ct) != null) return;
        await _logs.CreateAsync(new EmailActionLog
        {
            EmailId = review.EmailId,
            Subject = review.Subject,
            Sender = review.Sender,
            Action = action,
            SourceJob = "CleanupReview",
            Reason = reason
        }, ct);
    }
}
