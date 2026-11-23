using PlantDigitalization.Modules.Production.Domain;

namespace PlantDigitalization.Modules.Production.Shifts;

/// <summary>One occurrence of a shift: shift A on 23 November runs 06:00 to 14:00 plant time.</summary>
public sealed record ShiftInstance(DateOnly Date, string Code, string Name, DateTime StartUtc, DateTime EndUtc, DateTime BreakStartUtc, DateTime BreakEndUtc)
{
    public double Minutes => (EndUtc - StartUtc).TotalMinutes;
    public bool Contains(DateTime utc) => utc >= StartUtc && utc < EndUtc;
}

/// <summary>
/// Turns the plant's shift pattern into concrete windows. A shift belongs to the plant day it starts
/// on, so the night shift that begins at 22:00 on the 23rd and ends at 06:00 on the 24th is the 23rd's.
/// </summary>
public static class ShiftCalendar
{
    public static List<ShiftInstance> Between(IReadOnlyList<ShiftDefinition> shifts, DateOnly from, DateOnly to, TimeZoneInfo tz)
    {
        var list = new List<ShiftInstance>();
        for (var d = from; d <= to; d = d.AddDays(1))
            foreach (var s in shifts.OrderBy(s => s.SortOrder).ThenBy(s => s.StartMinute))
                list.Add(Instance(s, d, tz));
        return list;
    }

    public static ShiftInstance Instance(ShiftDefinition s, DateOnly date, TimeZoneInfo tz)
    {
        var localStart = date.ToDateTime(TimeOnly.MinValue).AddMinutes(s.StartMinute);
        var start = TimeZoneInfo.ConvertTimeToUtc(localStart, tz);
        var end = TimeZoneInfo.ConvertTimeToUtc(localStart.AddMinutes(s.DurationMinutes), tz);
        var breakStart = start.AddMinutes(s.BreakOffsetMinutes);
        return new ShiftInstance(date, s.Code, s.Name, start, end, breakStart, breakStart.AddMinutes(s.BreakMinutes));
    }

    /// <summary>The shift running at this moment, or the last one to have started if the pattern has a gap.</summary>
    public static ShiftInstance? At(IReadOnlyList<ShiftDefinition> shifts, DateTime utc, TimeZoneInfo tz)
    {
        if (shifts.Count == 0) return null;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, tz));
        var candidates = Between(shifts, today.AddDays(-1), today, tz);
        return candidates.LastOrDefault(i => i.Contains(utc)) ?? candidates.Where(i => i.StartUtc <= utc).MaxBy(i => i.StartUtc);
    }

    /// <summary>Minutes of [a, b) that fall inside [c, d).</summary>
    public static double Overlap(DateTime a, DateTime b, DateTime c, DateTime d)
    {
        var s = a > c ? a : c;
        var e = b < d ? b : d;
        return e > s ? (e - s).TotalMinutes : 0;
    }
}
