using System.Linq.Expressions;
using FluentAssertions;
using GOpsHub.API.Controllers;
using GOpsHub.Application.Common;
using GOpsHub.Application.Common.Interfaces;
using GOpsHub.Application.Common.Models;
using GOpsHub.Application.Features.Finance;
using GOpsHub.Domain.Entities;
using GOpsHub.Domain.Enums;
using GOpsHub.Domain.Interfaces;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;
using Xunit;

namespace GOpsHub.Tests.Unit;

public class FinanceSheetSyncTests
{
    [Fact]
    public void BuildRow_IncludesBalanceAfterAsTwelfthColumn()
    {
        var row = FinanceSheetSync.BuildRow(new Transaction
        {
            TransactionCode = "FT1",
            TransactionDate = new DateTime(2026, 11, 1, 8, 30, 0),
            BankName = "VCB",
            TransactionType = TransactionType.Credit,
            Amount = 100_000,
            BalanceAfter = 500_000
        });

        row.Should().HaveCount(12);
        row[3].Should().Be("+ Nhận");
        row[11].Should().Be(500_000m);
    }

    [Theory]
    [InlineData(null, "BaoCaoTaiChinh_2026_11")]
    [InlineData("Finance_{yyyy-MM}", "Finance_2026-11")]
    [InlineData("{yyyy}/{MM}", "2026/11")]
    public void FormatFileNamePattern_ExpandsDateTokens(string? pattern, string expected)
    {
        FinanceSheetSync.FormatFileNamePattern(pattern, new DateTime(2026, 11, 1)).Should().Be(expected);
    }

    [Fact]
    public async Task MonthlySummaryQuery_UsesVietnamMonthBoundaries()
    {
        var all = new List<Transaction>
        {
            // 2026-11-30 23:59 VN -> excluded from Dec 2026
            new() { TransactionDate = new DateTime(2026, 11, 30, 16, 59, 0, DateTimeKind.Utc), TransactionType = TransactionType.Debit, Amount = 100_000 },
            // 2026-12-01 01:00 VN -> included in Dec 2026
            new() { TransactionDate = new DateTime(2026, 11, 30, 18, 0, 0, DateTimeKind.Utc), TransactionType = TransactionType.Debit, Amount = 273_000 },
            // 2026-12-12 09:00 VN -> included in Dec 2026
            new() { TransactionDate = new DateTime(2026, 12, 12, 2, 0, 0, DateTimeKind.Utc), TransactionType = TransactionType.Credit, Amount = 500_000 }
        };

        var repo = Substitute.For<IRepository<Transaction>>();
        repo.FindAsync(Arg.Any<Expression<Func<Transaction, bool>>>(), Arg.Any<CancellationToken>())
            .Returns(ci => all.Where(ci.ArgAt<Expression<Func<Transaction, bool>>>(0).Compile()).ToList());

        var handler = new GetMonthlyFinanceSummaryQueryHandler(repo);
        var summary = await handler.HandleAsync(new GetMonthlyFinanceSummaryQuery(2026, 12));

        summary.TotalIncome.Should().Be(500_000m);
        summary.TotalExpense.Should().Be(273_000m);
        summary.NetBalance.Should().Be(227_000m);
        summary.TotalTransactions.Should().Be(2);
    }

    [Fact]
    public async Task DashboardSummary_AndMonthlyFinanceSummary_UseIdenticalUtcBoundaries()
    {
        var vnNow = VietnamTime.ToLocal(DateTime.UtcNow);
        var currentMonthStartVnUtc = new DateTime(vnNow.Year, vnNow.Month, 1, 0, 0, 0, DateTimeKind.Utc) - VietnamTime.Offset;

        var transactions = new List<Transaction>
        {
            // 1 minute before current VN month started -> must be excluded on BOTH Dashboard & Finance
            new() { TransactionDate = currentMonthStartVnUtc.AddMinutes(-1), TransactionType = TransactionType.Debit, Amount = 212_000 },
            // 1 minute after current VN month started -> must be included on BOTH
            new() { TransactionDate = currentMonthStartVnUtc.AddMinutes(1), TransactionType = TransactionType.Debit, Amount = 61_000 }
        };

        var txRepo = Substitute.For<IRepository<Transaction>>();
        txRepo.FindAsync(Arg.Any<Expression<Func<Transaction, bool>>>(), Arg.Any<CancellationToken>())
            .Returns(ci => transactions.Where(ci.ArgAt<Expression<Func<Transaction, bool>>>(0).Compile()).ToList());

        var cleanupRepo = Substitute.For<IRepository<CleanupLog>>();
        cleanupRepo.FindAsync(Arg.Any<Expression<Func<CleanupLog, bool>>>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<CleanupLog>());

        var controller = new DashboardController(
            cleanupRepo,
            Substitute.For<IRepository<AIDraft>>(),
            txRepo,
            Substitute.For<IRepository<SecurityAlert>>(),
            Substitute.For<IRepository<ExtractedSchedule>>(),
            Substitute.For<IGmailService>());

        var dashAction = await controller.GetSummary(CancellationToken.None);
        var dashOk = dashAction.Should().BeOfType<OkObjectResult>().Subject;
        var dashResp = dashOk.Value.Should().BeOfType<ApiResponse<object>>().Subject;
        var dashData = dashResp.Data!;
        var dashNet = (decimal)dashData.GetType().GetProperty("MonthlyNetBalance")!.GetValue(dashData)!;

        var financeSummary = await new GetMonthlyFinanceSummaryQueryHandler(txRepo)
            .HandleAsync(new GetMonthlyFinanceSummaryQuery());

        dashNet.Should().Be(-61_000m);
        financeSummary.NetBalance.Should().Be(dashNet);
    }
}
