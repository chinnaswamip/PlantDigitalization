using PlantDigitalization.Modules.Production.CheckSheets;
using PlantDigitalization.Modules.Production.Domain;
using PlantDigitalization.Modules.Production.Shifts;

namespace PlantDigitalization.Tests;

public class CheckSheetTests
{
    private static readonly TimeZoneInfo Ist = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
    private static readonly ShiftDefinition ShiftA = new() { Code = "A", Name = "Shift A", StartMinute = 6 * 60, DurationMinutes = 480, BreakOffsetMinutes = 240, BreakMinutes = 30 };
    private static readonly ShiftDefinition ShiftC = new() { Code = "C", Name = "Shift C", StartMinute = 22 * 60, DurationMinutes = 480, BreakOffsetMinutes = 240, BreakMinutes = 30 };

    [Fact]
    public void A_shift_check_falls_due_once_at_the_start_of_the_shift()
    {
        var s = ShiftCalendar.Instance(ShiftA, new DateOnly(2026, 11, 25), Ist);
        var t = new CheckSheetTemplate { Frequency = CheckFrequencies.Shift, GraceMinutes = 30 };
        var slot = Assert.Single(CheckSlots.For(t, s));
        Assert.Equal("20261125-A", slot.Key);
        Assert.Equal(s.StartUtc, slot.OpensUtc);
        Assert.Equal(s.StartUtc.AddMinutes(30), slot.DueUtc);
    }

    [Fact]
    public void An_interval_check_falls_due_every_interval_inside_the_shift_only()
    {
        var s = ShiftCalendar.Instance(ShiftA, new DateOnly(2026, 11, 25), Ist);
        var t = new CheckSheetTemplate { Frequency = CheckFrequencies.Interval, IntervalMinutes = 120, GraceMinutes = 30 };
        var slots = CheckSlots.For(t, s).ToList();
        // 08:00, 10:00 and 12:00; 14:00 is the next shift's.
        Assert.Equal(3, slots.Count);
        Assert.Equal(["20261125-A-1", "20261125-A-2", "20261125-A-3"], slots.Select(x => x.Key));
        Assert.Equal(s.StartUtc.AddHours(2), slots[0].OpensUtc);
        Assert.All(slots, x => Assert.True(x.OpensUtc < s.EndUtc));
    }

    [Fact]
    public void A_night_shift_check_belongs_to_the_day_the_shift_starts()
    {
        var s = ShiftCalendar.Instance(ShiftC, new DateOnly(2026, 11, 25), Ist);
        var t = new CheckSheetTemplate { Frequency = CheckFrequencies.Interval, IntervalMinutes = 120 };
        Assert.All(CheckSlots.For(t, s), x => { Assert.Equal(new DateOnly(2026, 11, 25), x.ShiftDate); Assert.StartsWith("20261125-C-", x.Key); });
    }

    [Fact]
    public void A_sheet_applies_to_its_processes_or_to_every_machine_when_none_are_listed()
    {
        var gear = new CheckSheetTemplate { Processes = ["Gear hobbing", "Gear shaping"] };
        Assert.True(CheckSlots.Applies(gear, "gear hobbing"));
        Assert.False(CheckSlots.Applies(gear, "CNC turning"));
        Assert.False(CheckSlots.Applies(gear, null));
        Assert.True(CheckSlots.Applies(new CheckSheetTemplate(), "CNC turning"));
    }

    [Theory]
    [InlineData(-45, true)]
    [InlineData(-5, true)]
    [InlineData(-46, false)]
    [InlineData(0, false)]
    public void A_measurement_is_ok_inside_its_limits_including_the_limits(double value, bool ok)
    {
        var span = new CheckItem { Kind = CheckItemKinds.Number, Lower = -45, Upper = -5 };
        Assert.Equal(ok, span.InLimits(value));
    }

    [Fact]
    public void A_one_sided_limit_checks_only_that_side()
    {
        var runout = new CheckItem { Kind = CheckItemKinds.Number, Upper = 25 };
        Assert.True(runout.InLimits(0));
        Assert.False(runout.InLimits(26));
    }
}
