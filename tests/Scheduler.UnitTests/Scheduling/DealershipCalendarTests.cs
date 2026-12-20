using Scheduler.Application.Scheduling;

namespace Scheduler.UnitTests.Scheduling;

public class DealershipCalendarTests
{
    // Europe/London: GMT (+00:00) in winter, BST (+01:00) in summer.
    // 2027-03-28: clocks go 01:00 GMT -> 02:00 BST (local 01:00-01:59 does not exist).
    // 2027-10-31: clocks go 02:00 BST -> 01:00 GMT (local 01:00-01:59 happens twice).
    private static DealershipCalendar London(TimeOnly open, TimeOnly close) => new("Europe/London", open, close);
    private static readonly DealershipCalendar Northside = London(new(8, 0), new(18, 0));

    private static DateTimeOffset Utc(int y, int mo, int d, int h, int mi, int s = 0) => new(y, mo, d, h, mi, s, TimeSpan.Zero);

    // ---- AC-5: 15-minute grid in local time ----

    [Theory]
    [InlineData(9, 0)]
    [InlineData(9, 15)]
    [InlineData(9, 30)]
    [InlineData(9, 45)]
    public void AC5_StartOnLocalQuarterHour_IsOnGrid(int localHour, int minute)
    {
        // July: local = UTC + 1
        Assert.True(Northside.IsOnGrid(Utc(2027, 7, 1, localHour - 1, minute)));
    }

    [Theory]
    [InlineData(9, 10, 0)]
    [InlineData(9, 1, 0)]
    [InlineData(9, 15, 30)]
    public void AC5_StartOffQuarterHour_IsNotOnGrid(int localHour, int minute, int second)
    {
        Assert.False(Northside.IsOnGrid(Utc(2027, 7, 1, localHour - 1, minute, second)));
    }

    [Fact]
    public void AC5_StartWithSubSecondPart_IsNotOnGrid()
    {
        Assert.False(Northside.IsOnGrid(Utc(2027, 7, 1, 8, 15).AddMilliseconds(1)));
    }

    [Fact]
    public void AC5_StartGivenWithNonUtcOffset_IsJudgedByTheInstant()
    {
        // 10:15+02:00 is 08:15Z, i.e. 09:15 in London in July.
        Assert.True(Northside.IsOnGrid(new DateTimeOffset(2027, 7, 1, 10, 15, 0, TimeSpan.FromHours(2))));
    }

    // ---- AC-6: opening hours in local time, [start, end) ----

    [Fact]
    public void AC6_StartExactlyAtOpening_IsWithinOpeningHours()
    {
        var start = Utc(2027, 7, 1, 7, 0); // 08:00 local
        Assert.True(Northside.IsWithinOpeningHours(start, start.AddMinutes(60)));
    }

    [Fact]
    public void AC6_EndExactlyAtClosing_IsWithinOpeningHours()
    {
        var start = Utc(2027, 7, 1, 16, 0); // 17:00 local, ends 18:00 local
        Assert.True(Northside.IsWithinOpeningHours(start, start.AddMinutes(60)));
    }

    [Fact]
    public void AC6_StartBeforeOpening_IsRejected()
    {
        var start = Utc(2027, 7, 1, 6, 45); // 07:45 local
        Assert.False(Northside.IsWithinOpeningHours(start, start.AddMinutes(60)));
    }

    [Fact]
    public void AC6_EndAfterClosing_IsRejected()
    {
        var start = Utc(2027, 7, 1, 16, 15); // 17:15 local, ends 18:15 local
        Assert.False(Northside.IsWithinOpeningHours(start, start.AddMinutes(60)));
    }

    [Fact]
    public void AC6_IntervalRunningPastMidnightIntoNextDay_IsRejected()
    {
        var allDay = London(new(0, 0), new(23, 45));
        var start = Utc(2027, 7, 1, 22, 30); // 23:30 local, ends 00:30 next day
        Assert.False(allDay.IsWithinOpeningHours(start, start.AddMinutes(60)));
    }

    [Fact]
    public void AC6_OpeningHoursFollowLocalTime_AcrossSeasons()
    {
        // 07:30Z is 08:30 local in July (open) but 07:30 local in January (closed).
        var july = Utc(2027, 7, 1, 7, 30);
        var january = Utc(2027, 1, 14, 7, 30);
        Assert.True(Northside.IsWithinOpeningHours(july, july.AddMinutes(60)));
        Assert.False(Northside.IsWithinOpeningHours(january, january.AddMinutes(60)));
    }

    // ---- AC-25: local <-> UTC conversion in one place, DST included ----

    [Fact]
    public void AC25_ToLocal_ReturnsSameInstantWithLocalOffset()
    {
        var local = Northside.ToLocal(Utc(2027, 7, 1, 8, 0));
        Assert.Equal(new DateTimeOffset(2027, 7, 1, 9, 0, 0, TimeSpan.FromHours(1)), local);
        Assert.Equal(TimeSpan.FromHours(1), local.Offset);
    }

    [Fact]
    public void AC25_LocalDateOf_UsesDealershipTimezone()
    {
        // 23:30Z on 1 July is 00:30 on 2 July in London.
        Assert.Equal(new DateOnly(2027, 7, 2), Northside.LocalDateOf(Utc(2027, 7, 1, 23, 30)));
    }

    [Fact]
    public void AC25_DayRangeUtc_SummerDay_StartsAtLocalMidnight()
    {
        var (start, end) = Northside.DayRangeUtc(new DateOnly(2027, 7, 2));
        Assert.Equal(Utc(2027, 7, 1, 23, 0), start);
        Assert.Equal(Utc(2027, 7, 2, 23, 0), end);
    }

    [Fact]
    public void AC25_DayRangeUtc_SpringForwardDay_Is23Hours()
    {
        var (start, end) = Northside.DayRangeUtc(new DateOnly(2027, 3, 28));
        Assert.Equal(TimeSpan.FromHours(23), end - start);
    }

    [Fact]
    public void AC25_DayRangeUtc_FallBackDay_Is25Hours()
    {
        var (start, end) = Northside.DayRangeUtc(new DateOnly(2027, 10, 31));
        Assert.Equal(TimeSpan.FromHours(25), end - start);
    }

    [Fact]
    public void AC25_GridStartsOn_NormalDay_CoversOpeningHoursInLocalTime()
    {
        var starts = Northside.GridStartsOn(new DateOnly(2027, 7, 1));

        Assert.Equal(40, starts.Count); // 08:00 .. 17:45
        Assert.Equal(new DateTimeOffset(2027, 7, 1, 8, 0, 0, TimeSpan.FromHours(1)), starts[0]);
        Assert.Equal(new DateTimeOffset(2027, 7, 1, 17, 45, 0, TimeSpan.FromHours(1)), starts[^1]);
        Assert.All(starts, s => Assert.Equal(TimeSpan.FromHours(1), s.Offset));
    }

    [Fact]
    public void AC25_GridStartsOn_SpringForward_SkipsNonexistentLocalTimes()
    {
        var night = London(new(0, 0), new(3, 0));

        var starts = night.GridStartsOn(new DateOnly(2027, 3, 28));

        // 00:00-00:45 GMT, then 02:00-02:45 BST; 01:xx does not exist.
        Assert.Equal(8, starts.Count);
        Assert.DoesNotContain(starts, s => s.Hour == 1);
        Assert.Equal(Utc(2027, 3, 28, 0, 45), starts[3]);
        Assert.Equal(Utc(2027, 3, 28, 1, 0), starts[4]); // 02:00 BST
    }

    [Fact]
    public void AC25_GridStartsOn_FallBack_ListsAmbiguousTimesForBothOffsets()
    {
        var night = London(new(0, 0), new(3, 0));

        var starts = night.GridStartsOn(new DateOnly(2027, 10, 31));

        // 00:00-00:45 BST, 01:00-01:45 BST, 01:00-01:45 GMT, 02:00-02:45 GMT
        Assert.Equal(16, starts.Count);
        Assert.Equal(starts.Count, starts.Select(s => s.UtcDateTime).Distinct().Count());
        Assert.Equal(starts.OrderBy(s => s.UtcDateTime), starts);
        Assert.Equal(2, starts.Count(s => s.Hour == 1 && s.Minute == 0));
    }

    [Fact]
    public void AC25_UnknownTimezone_Throws()
    {
        Assert.ThrowsAny<TimeZoneNotFoundException>(() => new DealershipCalendar("Not/AZone", new(8, 0), new(18, 0)));
    }
}
