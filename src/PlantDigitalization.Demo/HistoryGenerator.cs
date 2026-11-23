using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.Production.Domain;
using PlantDigitalization.Modules.Production.Shifts;

namespace PlantDigitalization.Demo;

/// <summary>
/// Simulates the plant's recent past, part by part: running, stops of realistic lengths and causes, the
/// planned break, weekly preventive maintenance, changeovers between orders and the odd network drop.
/// A few machines carry a characteristic problem so the analysis has something to find.
/// Deterministic for a given seed.
/// </summary>
internal sealed class HistoryGenerator
{
    public sealed record Lamp(Guid MachineId, string Channel, bool On, DateTime At);
    public sealed record Link(Guid MachineId, bool Online, DateTime At, DateTime LastSeen);
    public sealed record Count(Guid MachineId, DateTime At, int Good, int Reject);
    public sealed record Reason(Guid MachineId, DateTime StopStart, string Code, string? Comment, string By, DateTime At);

    public sealed class Order
    {
        public int Index;
        public Guid MachineId;
        public DemoMachine Def = null!;
        public string Material = "";
        public int Quantity;
        public DateTime PlannedStart, PlannedEnd;
        public DateTime? ActualStart, ActualEnd;
        public string Number = "";
    }

    /// <summary>A shift's work on one order: what a confirmation reports.</summary>
    public sealed class ShiftWork
    {
        public Order Order = null!;
        public ShiftInstance Shift = null!;
        public int Good, Reject;
        public double RunMinutes;
    }

    public List<Lamp> Lamps { get; } = new();
    public List<Link> Links { get; } = new();
    public List<Count> Counts { get; } = new();
    public List<Reason> Reasons { get; } = new();
    public List<Order> Orders { get; } = new();
    public Dictionary<(int Order, DateTime Shift), ShiftWork> Work { get; } = new();

    private readonly List<ShiftInstance> _shifts;
    private readonly DateTime _now;
    private readonly TimeZoneInfo _tz;

    private HistoryGenerator(List<ShiftInstance> shifts, DateTime now, TimeZoneInfo tz)
    {
        _shifts = shifts;
        _now = now;
        _tz = tz;
    }

    public static HistoryGenerator Run(IReadOnlyList<(DemoMachine Def, Guid Id)> machines, List<ShiftDefinition> defs, TimeZoneInfo tz, DateTime startUtc, DateTime nowUtc, int seed)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(nowUtc, tz));
        var first = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(startUtc, tz));
        var shifts = ShiftCalendar.Between(defs, first.AddDays(-1), today.AddDays(1), tz);
        var g = new HistoryGenerator(shifts, nowUtc, tz);
        foreach (var (def, id) in machines) g.Machine(def, id, startUtc, new Random(seed * 31 + def.Number));
        g.FutureOrders(machines, new Random(seed + 7));
        var n = 0;
        foreach (var o in g.Orders.OrderBy(o => o.PlannedStart).ThenBy(o => o.Def.Number)) o.Number = (100041201 + n++).ToString();
        return g;
    }

    private ShiftInstance ShiftAt(DateTime t) => _shifts.Last(s => s.StartUtc <= t);
    private ShiftInstance? BreakAt(DateTime t) => _shifts.FirstOrDefault(s => t >= s.BreakStartUtc && t < s.BreakEndUtc);
    private DateTime NextBreak(DateTime t) => _shifts.Where(s => s.BreakStartUtc > t).Select(s => s.BreakStartUtc).DefaultIfEmpty(t.AddDays(1)).Min();

    private static double Exp(Random r, double mean) => -Math.Log(1 - r.NextDouble()) * mean;
    private static double Between(Random r, double a, double b) => a + r.NextDouble() * (b - a);
    private static T Pick<T>(Random r, IReadOnlyList<(T Item, double Weight)> items)
    {
        var x = r.NextDouble() * items.Sum(i => i.Weight);
        foreach (var (item, w) in items) { if ((x -= w) <= 0) return item; }
        return items[^1].Item;
    }

    private Order NewOrder(DemoMachine def, Guid id, DateTime at, int sequence, Random r)
    {
        var hours = Between(r, 9, 20);
        var quantity = Math.Max(50, (int)Math.Round(hours * 3600 / def.CycleSeconds * 0.8 / 10) * 10);
        var plannedStart = at.AddMinutes(-Between(r, 0, 180));
        var order = new Order
        {
            Index = Orders.Count, MachineId = id, Def = def, Material = def.Materials[sequence % def.Materials.Length], Quantity = quantity,
            PlannedStart = plannedStart, PlannedEnd = plannedStart.AddSeconds(quantity * def.CycleSeconds / 0.85),
        };
        Orders.Add(order);
        return order;
    }

    private void AddWork(Order o, DateTime from, DateTime to, int good, int reject)
    {
        foreach (var s in _shifts)
        {
            var minutes = ShiftCalendar.Overlap(from, to, s.StartUtc, s.EndUtc);
            var partHere = good + reject > 0 && from >= s.StartUtc && from < s.EndUtc;
            if (minutes <= 0 && !partHere) continue;
            if (!Work.TryGetValue((o.Index, s.StartUtc), out var w)) Work[(o.Index, s.StartUtc)] = w = new ShiftWork { Order = o, Shift = s };
            w.RunMinutes += minutes;
            if (partHere) { w.Good += good; w.Reject += reject; }
        }
    }

    private void Machine(DemoMachine def, Guid id, DateTime start, Random r)
    {
        var t = start;
        Links.Add(new Link(id, true, t, t));
        Lamps.Add(new Lamp(id, SignalChannels.Run, true, t));
        Lamps.Add(new Lamp(id, SignalChannels.Stop, false, t));

        var sequence = 0;
        var order = NewOrder(def, id, t, sequence++, r);
        order.ActualStart = t;
        var made = 0;
        var bucket = new Dictionary<(DateTime, int), (DateTime First, int Good, int Reject)>();
        var rejectRate = def.Weakness == "quality" ? 0.028 : def.Kind == MachineKinds.Conventional ? 0.016 : 0.009;

        // Weekly preventive maintenance: one weekday, 07:00 plant time, 90 minutes.
        var pmDay = (DayOfWeek)(def.Number % 6 + 1);
        var pm = _shifts.Where(s => s.Code == "A" && s.StartUtc >= start && TimeZoneInfo.ConvertTimeFromUtc(s.StartUtc, _tz).DayOfWeek == pmDay)
            .Select(s => s.StartUtc.AddHours(1)).ToList();
        // Rare network drops on three conventional machines.
        var drops = def.Number is 3 or 9 or 16
            ? Enumerable.Range(0, 3).Select(_ => start.AddMinutes(Between(r, 60, (_now - start).TotalMinutes - 240))).OrderBy(x => x).ToList()
            : new List<DateTime>();

        void Stop(DateTime from, double minutes, string? code, string? comment, double tagChance)
        {
            var end = from.AddMinutes(minutes);
            if (end > _now) end = _now;
            if (end <= from) return;
            Lamps.Add(new Lamp(id, SignalChannels.Run, false, from));
            Lamps.Add(new Lamp(id, SignalChannels.Stop, true, from));
            if (end < _now)
            {
                Lamps.Add(new Lamp(id, SignalChannels.Stop, false, end));
                Lamps.Add(new Lamp(id, SignalChannels.Run, true, end));
            }
            var recent = end > _now.AddHours(-3);
            if (code is not null && minutes >= 2 && r.NextDouble() < (recent ? tagChance * 0.8 : tagChance))
            {
                var at = end.AddMinutes(Between(r, 4, 25));
                if (at < _now) Reasons.Add(new Reason(id, from, code, comment, DemoPlant.Operators[r.Next(DemoPlant.Operators.Length)], at));
            }
            t = end;
        }

        while (t < _now)
        {
            // Planned break: lamps off, nobody at the machine.
            if (BreakAt(t) is { } br)
            {
                Lamps.Add(new Lamp(id, SignalChannels.Run, false, t));
                t = br.BreakEndUtc < _now ? br.BreakEndUtc : _now;
                if (t < _now) Lamps.Add(new Lamp(id, SignalChannels.Run, true, t));
                continue;
            }
            if (pm.FirstOrDefault(p => p <= t && t < p.AddMinutes(90)) is var pmStart && pmStart != default)
            {
                Stop(t, (pmStart.AddMinutes(90) - t).TotalMinutes, "PM", "Weekly PM as per schedule", 1.0);
                pm.Remove(pmStart);
                continue;
            }
            if (drops.Count > 0 && drops[0] <= t)
            {
                var back = t.AddMinutes(Between(r, 12, 40));
                if (back > _now) back = _now;
                Links.Add(new Link(id, false, t.AddMinutes(3), t));
                Links.Add(new Link(id, true, back, back));
                drops.RemoveAt(0);
                t = back;
                continue;
            }

            var shift = ShiftAt(t);
            var night = shift.Code == "C";
            var runFor = Exp(r, def.MtbfMinutes * (night ? 0.8 : 1));
            var limit = new[] { t.AddMinutes(runFor), NextBreak(t), _now, pm.Where(p => p > t).DefaultIfEmpty(_now).Min() }.Min();
            if (drops.Count > 0 && drops[0] < limit) limit = drops[0];

            // Make parts until the run ends or the order is complete.
            var runStart = t;
            var completed = false;
            var cycle = def.CycleSeconds / def.Pace * (night ? 1.06 : 1);
            var partAt = t.AddSeconds(cycle * Between(r, 0.95, 1.12));
            while (partAt <= limit)
            {
                var reject = r.NextDouble() < rejectRate ? 1 : 0;
                var key = (new DateTime(partAt.Ticks - partAt.Ticks % TimeSpan.FromMinutes(10).Ticks, DateTimeKind.Utc), order.Index);
                var b = bucket.TryGetValue(key, out var x) ? x : (partAt, 0, 0);
                bucket[key] = (b.Item1, b.Item2 + 1 - reject, b.Item3 + reject);
                AddWork(order, partAt, partAt, 1 - reject, reject);
                made += 1 - reject;
                t = partAt;
                if (made >= order.Quantity) { completed = true; break; }
                partAt = partAt.AddSeconds(cycle * Between(r, 0.95, 1.12));
            }
            if (!completed) t = limit;
            AddWork(order, runStart, t, 0, 0);

            // A short amber warning now and then while running (still producing).
            if (!completed && (t - runStart).TotalMinutes > 20 && r.NextDouble() < 0.12)
            {
                var w = runStart.AddMinutes(Between(r, 5, (t - runStart).TotalMinutes - 10));
                Lamps.Add(new Lamp(id, SignalChannels.Warning, true, w));
                Lamps.Add(new Lamp(id, SignalChannels.Warning, false, w.AddMinutes(Between(r, 2, 7))));
            }
            if (t >= _now) break;

            if (completed)
            {
                order.ActualEnd = t;
                order = NewOrder(def, id, t, sequence++, r);
                made = 0;
                Stop(t, Between(r, 18, 40), "SETUP", "Changeover to new part", 0.95);
                order.ActualStart = t < _now ? t : _now;
                continue;
            }
            if (BreakAt(t) is not null || t == NextBreak(runStart) || (drops.Count > 0 && drops[0] <= t) || pm.Any(p => p <= t)) continue;

            var (code, minutes) = NextStop(def, night, r);
            var comments = code is not null && DemoPlant.Comments.TryGetValue(code, out var cs) && r.NextDouble() < 0.55 ? cs[r.Next(cs.Length)] : null;
            Stop(t, minutes, code, comments, 0.93);
        }

        foreach (var kv in bucket) Counts.Add(new Count(id, kv.Value.First, kv.Value.Good, kv.Value.Reject));

        // Hand over to the live simulator in a known state: running, lamps as the simulator starts them.
        Lamps.Add(new Lamp(id, SignalChannels.Stop, false, _now));
        Lamps.Add(new Lamp(id, SignalChannels.Warning, false, _now));
        Lamps.Add(new Lamp(id, SignalChannels.Run, true, _now));
    }

    /// <summary>The next stop: its reason and length. Micro-stops carry no reason; long ones are mostly breakdowns.</summary>
    private static (string? Code, double Minutes) NextStop(DemoMachine def, bool night, Random r)
    {
        var w = def.Weakness;
        var cls = Pick(r, [("micro", 0.25), ("short", 0.38), ("medium", 0.27), ("long", w == "breakdown" ? 0.2 : 0.1)]);
        switch (cls)
        {
            case "micro": return (null, Between(r, 0.4, 1.8));
            case "short":
                return (Pick(r, [("TOOL", 3.0), ("QC-WAIT", w == "quality" ? 6 : 2.5), ("OPR", w == "operator" || night ? 4 : 1.8), ("MAT", w == "material" ? 4 : 1), ("CRANE", 1.0), ("BRK-MEC", 0.5)]),
                    Between(r, 2, 8));
            case "medium":
                return (Pick(r, [("TOOL", 2.0), ("SETUP", 1.5), ("MAT", w == "material" ? 6 : 2), ("QC-WAIT", w == "quality" ? 5 : 1.5), ("QC-REWORK", w == "quality" ? 2.5 : 1),
                    ("BRK-ELE", 1.0), ("OPR", night ? 1.5 : 0.6), ("CRANE", 0.6)]), Between(r, 8, 35));
            default:
                return (Pick(r, [("BRK-MEC", w == "breakdown" ? 6 : 3), ("BRK-HYD", 1.5), ("BRK-ELE", 2.0), ("POWER", 0.8), ("MAT", w == "material" ? 3 : 1)]), Between(r, 35, 140));
        }
    }

    /// <summary>The work queue SAP has released but the floor has not started: about two days per work centre.</summary>
    private void FutureOrders(IReadOnlyList<(DemoMachine Def, Guid Id)> machines, Random r)
    {
        foreach (var (def, id) in machines)
        {
            var running = Orders.Last(o => o.MachineId == id);
            var next = running.PlannedStart.AddSeconds(running.Quantity * def.CycleSeconds / 0.85) + TimeSpan.FromMinutes(30);
            if (next < _now) next = _now.AddMinutes(Between(r, 30, 240));
            var sequence = Orders.Count(o => o.MachineId == id);
            for (var i = 0; i < 3; i++)
            {
                var o = NewOrder(def, id, next, sequence++, r);
                o.PlannedStart = next;
                o.PlannedEnd = next.AddSeconds(o.Quantity * def.CycleSeconds / 0.85);
                next = o.PlannedEnd.AddMinutes(30);
            }
        }
    }
}
