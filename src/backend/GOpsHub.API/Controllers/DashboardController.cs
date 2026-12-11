using GOpsHub.Application.Common.Interfaces;
using GOpsHub.Application.Common.Models;
using GOpsHub.Domain.Entities;
using GOpsHub.Domain.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GOpsHub.API.Controllers;

[ApiController]
[Route("api/v1/[controller]")]
[Authorize]
public class DashboardController : ControllerBase
{
    private readonly IRepository<CleanupLog> _cleanupLogRepo;
    private readonly IRepository<AIDraft> _draftRepo;
    private readonly IRepository<Transaction> _transactionRepo;
    private readonly IRepository<SecurityAlert> _alertRepo;
    private readonly IRepository<ExtractedSchedule> _scheduleRepo;
    private readonly IGmailService _gmailService;

    public DashboardController(
        IRepository<CleanupLog> cleanupLogRepo,
        IRepository<AIDraft> draftRepo,
        IRepository<Transaction> transactionRepo,
        IRepository<SecurityAlert> alertRepo,
        IRepository<ExtractedSchedule> scheduleRepo,
        IGmailService gmailService)
    {
        _cleanupLogRepo = cleanupLogRepo;
        _draftRepo = draftRepo;
        _transactionRepo = transactionRepo;
        _alertRepo = alertRepo;
        _scheduleRepo = scheduleRepo;
        _gmailService = gmailService;
    }

    /// <summary>
    /// Summary cards for Dashboard view
    /// </summary>
    [HttpGet("summary")]
    public async Task<IActionResult> GetSummary(CancellationToken ct)
    {
        var today = GOpsHub.Application.Common.VietnamTime.StartOfTodayUtc();

        var cleanupLogs = await _cleanupLogRepo.FindAsync(x => x.ExecutedAt >= today, ct);
        var cleanedToday = cleanupLogs.Sum(x => x.TotalTrashed + x.TotalArchived);

        var unreadEmails = await _gmailService.GetUnreadEmailCountAsync(ct);

        var vnNow = GOpsHub.Application.Common.VietnamTime.ToLocal(DateTime.UtcNow);
        var monthStartVnAsUtc = new DateTime(vnNow.Year, vnNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var monthStart = monthStartVnAsUtc - GOpsHub.Application.Common.VietnamTime.Offset;
        var monthEnd = monthStartVnAsUtc.AddMonths(1) - GOpsHub.Application.Common.VietnamTime.Offset;
        var monthTransactions = await _transactionRepo.FindAsync(x => x.TransactionDate >= monthStart && x.TransactionDate < monthEnd, ct);
        var totalIncome = monthTransactions.Where(x => x.TransactionType == Domain.Enums.TransactionType.Credit).Sum(x => x.Amount);
        var totalExpense = monthTransactions.Where(x => x.TransactionType == Domain.Enums.TransactionType.Debit).Sum(x => x.Amount);

        var activeAlerts = await _alertRepo.CountAsync(x => !x.IsResolved, ct);
        var pendingDrafts = await _draftRepo.CountAsync(x => x.Status == Domain.Enums.DraftStatus.Pending, ct);
        var pendingSchedules = await _scheduleRepo.CountAsync(x => x.Status == Domain.Enums.ScheduleStatus.PendingConfirm, ct);

        return Ok(ApiResponse<object>.Ok(new
        {
            CleanedToday = cleanedToday,
            UnreadEmails = unreadEmails,
            MonthlyIncome = totalIncome,
            MonthlyExpense = totalExpense,
            MonthlyNetBalance = totalIncome - totalExpense,
            ActiveAlerts = activeAlerts,
            PendingDraftsCount = pendingDrafts,
            PendingSchedulesCount = pendingSchedules
        }));
    }
}
