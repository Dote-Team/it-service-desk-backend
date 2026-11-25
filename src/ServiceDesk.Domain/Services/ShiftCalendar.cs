using ServiceDesk.Domain.Entities;

namespace ServiceDesk.Domain.Services;

/// <summary>A concrete occurrence of a shift. Times are in the center's local time zone.</summary>
/// <param name="WorkDate">The date the shift STARTS on (the night shift 23:00–07:00 belongs to the evening it begins).</param>
public record ShiftWindow(Shift Shift, DateOnly WorkDate, DateTime LocalStart, DateTime LocalEnd)
{
    public bool Contains(DateTime local) => local >= LocalStart && local < LocalEnd;
}

/// <summary>Pure shift arithmetic (24/7 coverage, overnight shifts cross midnight).</summary>
public static class ShiftCalendar
{
    public static ShiftWindow Window(Shift shift, DateOnly workDate)
    {
        var start = workDate.ToDateTime(shift.StartTime);
        var endDate = shift.EndTime > shift.StartTime ? workDate : workDate.AddDays(1);
        return new ShiftWindow(shift, workDate, start, endDate.ToDateTime(shift.EndTime));
    }

    /// <summary>The shift running at <paramref name="localNow"/>, or null if the schedule has a gap.</summary>
    public static ShiftWindow? Resolve(IEnumerable<Shift> shifts, DateTime localNow)
    {
        var today = DateOnly.FromDateTime(localNow);
        foreach (var shift in shifts)
        {
            // An overnight shift running now may have started yesterday.
            foreach (var date in new[] { today, today.AddDays(-1) })
            {
                var window = Window(shift, date);
                if (window.Contains(localNow)) return window;
            }
        }
        return null;
    }

    /// <summary>The first shift starting at or after the end of <paramref name="current"/>.</summary>
    public static ShiftWindow? Next(IEnumerable<Shift> shifts, ShiftWindow current) =>
        shifts.SelectMany(s => new[] { Window(s, current.WorkDate), Window(s, current.WorkDate.AddDays(1)) })
            .Where(w => w.LocalStart >= current.LocalEnd)
            .OrderBy(w => w.LocalStart)
            .FirstOrDefault();

    /// <summary>All shift occurrences of one work date, in start order.</summary>
    public static IReadOnlyList<ShiftWindow> Day(IEnumerable<Shift> shifts, DateOnly workDate) =>
        shifts.Select(s => Window(s, workDate)).OrderBy(w => w.LocalStart).ToList();
}
