namespace GOpsHub.Application.Common;

/// <summary>
/// Vietnam (UTC+7, no DST) day boundaries. The server clock is UTC, but "today" for the user starts at 00:00 ICT,
/// so counters and the daily digest must not use <c>DateTime.UtcNow.Date</c>.
/// </summary>
public static class VietnamTime
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(7);

    public static DateTime ToLocal(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).Add(Offset);

    /// <summary>UTC instant of the most recent 00:00 in Vietnam.</summary>
    public static DateTime StartOfTodayUtc(DateTime? utcNow = null)
    {
        var local = ToLocal(utcNow ?? DateTime.UtcNow);
        return DateTime.SpecifyKind(local.Date - Offset, DateTimeKind.Utc);
    }

    /// <summary>Half-open UTC range [StartUtc, EndUtc) covering a Vietnam calendar month.</summary>
    public static (DateTime StartUtc, DateTime EndUtc) MonthRangeUtc(int year, int month)
    {
        var monthStartVnAsUtc = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
        return (monthStartVnAsUtc - Offset, monthStartVnAsUtc.AddMonths(1) - Offset);
    }

    /// <summary>Half-open UTC range [StartUtc, EndUtc) for the current Vietnam calendar month.</summary>
    public static (DateTime StartUtc, DateTime EndUtc) CurrentMonthRangeUtc(DateTime? utcNow = null)
    {
        var local = ToLocal(utcNow ?? DateTime.UtcNow);
        return MonthRangeUtc(local.Year, local.Month);
    }

    /// <summary>Parses "HH:mm" and returns a cron "m H * * *"; falls back to <paramref name="defaultTime"/> on bad input.</summary>
    public static string DailyCron(string? hhmm, string defaultTime = "19:00")
    {
        var (h, m) = Parse(hhmm) ?? Parse(defaultTime) ?? (19, 0);
        return $"{m} {h} * * *";
    }

    public static string NormalizeTime(string? hhmm, string defaultTime = "19:00")
    {
        var (h, m) = Parse(hhmm) ?? Parse(defaultTime) ?? (19, 0);
        return $"{h:00}:{m:00}";
    }

    private static (int H, int M)? Parse(string? hhmm)
    {
        if (string.IsNullOrWhiteSpace(hhmm)) return null;
        var parts = hhmm.Trim().Split(':');
        if (parts.Length != 2 ||
            !int.TryParse(parts[0], out var h) || !int.TryParse(parts[1], out var m) ||
            h is < 0 or > 23 || m is < 0 or > 59) return null;
        return (h, m);
    }

    public static TimeZoneInfo TimeZone
    {
        get
        {
            foreach (var id in new[] { "Asia/Ho_Chi_Minh", "SE Asia Standard Time" })
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
                catch (TimeZoneNotFoundException) { }
                catch (InvalidTimeZoneException) { }
            }
            return TimeZoneInfo.CreateCustomTimeZone("ICT", Offset, "ICT", "ICT");
        }
    }
}
