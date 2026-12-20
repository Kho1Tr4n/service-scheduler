using Scheduler.Domain;

namespace Scheduler.Application.Scheduling;

/// <summary>
/// The only place that converts between a dealership's local time and UTC.
/// The 15-minute grid and opening hours are defined in local time; instants are compared as instants.
/// </summary>
public sealed class DealershipCalendar
{
    public const int GridMinutes = 15;

    private readonly TimeZoneInfo _zone;
    private readonly TimeOnly _opening;
    private readonly TimeOnly _closing;

    /// <param name="timezoneId">IANA id, e.g. "Europe/London". Throws <see cref="TimeZoneNotFoundException"/> if unknown.</param>
    public DealershipCalendar(string timezoneId, TimeOnly openingTime, TimeOnly closingTime)
    {
        _zone = TimeZoneInfo.FindSystemTimeZoneById(timezoneId);
        _opening = openingTime;
        _closing = closingTime;
    }

    public static DealershipCalendar For(Dealership dealership) =>
        new(dealership.Timezone, dealership.OpeningTime, dealership.ClosingTime);

    /// <summary>The same instant, expressed with the dealership's UTC offset at that instant.</summary>
    public DateTimeOffset ToLocal(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, _zone);

    public DateOnly LocalDateOf(DateTimeOffset instant) => DateOnly.FromDateTime(ToLocal(instant).DateTime);

    /// <summary>True when the local time is :00, :15, :30 or :45 with no seconds or sub-second part.</summary>
    public bool IsOnGrid(DateTimeOffset start)
    {
        var local = ToLocal(start);
        return local.Minute % GridMinutes == 0 && local.TimeOfDay.Ticks % TimeSpan.TicksPerMinute == 0;
    }

    /// <summary>True when [start, end) lies inside opening hours of the start's local day.</summary>
    public bool IsWithinOpeningHours(DateTimeOffset start, DateTimeOffset end)
    {
        var localStart = ToLocal(start);
        var localEnd = ToLocal(end);
        var day = localStart.Date;

        var opensAt = day + _opening.ToTimeSpan();
        var closesAt = day + _closing.ToTimeSpan();

        return localStart.DateTime >= opensAt && localEnd.DateTime <= closesAt && end > start;
    }

    /// <summary>UTC range [start, end) covering one local day (23 or 25 hours on DST change days).</summary>
    public (DateTimeOffset Start, DateTimeOffset End) DayRangeUtc(DateOnly localDate) =>
        (StartOfLocalDayUtc(localDate), StartOfLocalDayUtc(localDate.AddDays(1)));

    /// <summary>
    /// Grid start times in [opening, closing) of a local day, as local DateTimeOffsets, ordered by instant.
    /// Local times that do not exist (spring forward) are skipped; ambiguous ones (fall back) appear once per offset.
    /// Whether a service of a given length fits is checked separately with <see cref="IsWithinOpeningHours"/>.
    /// </summary>
    public IReadOnlyList<DateTimeOffset> GridStartsOn(DateOnly localDate)
    {
        var result = new List<DateTimeOffset>();
        var day = localDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);

        for (var t = _opening.ToTimeSpan(); t < _closing.ToTimeSpan(); t += TimeSpan.FromMinutes(GridMinutes))
        {
            var local = day + t;
            if (_zone.IsInvalidTime(local))
                continue;

            if (_zone.IsAmbiguousTime(local))
                result.AddRange(_zone.GetAmbiguousTimeOffsets(local).Select(o => new DateTimeOffset(local, o)));
            else
                result.Add(new DateTimeOffset(local, _zone.GetUtcOffset(local)));
        }

        return result.OrderBy(s => s.UtcDateTime).ToList();
    }

    private DateTimeOffset StartOfLocalDayUtc(DateOnly localDate)
    {
        // Midnight itself can be skipped by a DST change in some zones; the day then starts at the first valid time.
        var local = localDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        while (_zone.IsInvalidTime(local))
            local = local.AddMinutes(GridMinutes);

        var offset = _zone.IsAmbiguousTime(local)
            ? _zone.GetAmbiguousTimeOffsets(local).Max() // earliest instant
            : _zone.GetUtcOffset(local);

        return new DateTimeOffset(local, offset).ToUniversalTime();
    }
}
