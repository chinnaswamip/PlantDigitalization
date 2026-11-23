using Microsoft.Extensions.Time.Testing;
using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.MachineMonitoring.Engine;

namespace PlantDigitalization.Tests;

public class StateEngineTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 10, 14, 6, 0, 0, TimeSpan.Zero));
    private readonly MonitoringOptions _options = new();
    private readonly Guid _machine = Guid.NewGuid();
    private StateEngine NewEngine() => new(_options, _clock);

    [Fact]
    public void First_message_brings_the_machine_online_and_records_the_change()
    {
        var engine = NewEngine();
        var change = engine.ApplyLamp(_machine, SignalChannels.Run, true);

        Assert.Equal(MachineStatuses.Running, change.Snapshot.Status);
        Assert.NotNull(change.Connectivity);
        Assert.True(change.Connectivity!.IsOnline);
        Assert.Single(change.LampEvents);
    }

    [Fact]
    public void Repeat_of_the_same_value_is_proof_of_life_but_not_history()
    {
        var engine = NewEngine();
        engine.ApplyLamp(_machine, SignalChannels.Run, true);
        _clock.Advance(TimeSpan.FromSeconds(30));
        var repeat = engine.ApplyLamp(_machine, SignalChannels.Run, true);

        Assert.Empty(repeat.LampEvents);
        Assert.Null(repeat.Connectivity);
        Assert.Equal(_clock.GetUtcNow().UtcDateTime, repeat.Snapshot.Green.LastMessageUtc!.Value, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public void Rapid_toggles_are_a_blink_and_settle_after_the_gap()
    {
        var engine = NewEngine();
        engine.ApplyLamp(_machine, SignalChannels.Warning, true);
        _clock.Advance(TimeSpan.FromSeconds(1));
        var second = engine.ApplyLamp(_machine, SignalChannels.Warning, false);
        Assert.True(second.Snapshot.Yellow.IsBlinking);

        _clock.Advance(TimeSpan.FromSeconds(4));
        var tick = engine.Tick();
        Assert.False(tick.Single().Snapshot.Yellow.IsBlinking);
    }

    [Fact]
    public void Slow_toggles_are_not_a_blink()
    {
        var engine = NewEngine();
        engine.ApplyLamp(_machine, SignalChannels.Stop, true);
        _clock.Advance(TimeSpan.FromSeconds(10));
        Assert.False(engine.ApplyLamp(_machine, SignalChannels.Stop, false).Snapshot.Red.IsBlinking);
    }

    [Fact]
    public void Goes_offline_after_the_threshold_and_records_when_it_was_last_heard()
    {
        var engine = NewEngine();
        var lastHeard = engine.ApplyLamp(_machine, SignalChannels.Run, true).Snapshot.LastSeenUtc;

        _clock.Advance(TimeSpan.FromSeconds(_options.OfflineThresholdSeconds - 1));
        Assert.DoesNotContain(engine.Tick(), c => c.Connectivity is not null);

        _clock.Advance(TimeSpan.FromSeconds(2));
        var change = engine.Tick().Single(c => c.Connectivity is not null);
        Assert.False(change.Connectivity!.IsOnline);
        Assert.Equal(lastHeard, change.Connectivity.LastSeenUtc);
        Assert.Equal(MachineStatuses.Offline, change.Snapshot.Status);
        // The lamp keeps its last real value: offline does not mean "off".
        Assert.True(change.Snapshot.Green.IsOn);
    }

    [Fact]
    public void Heartbeat_repairs_a_missed_lamp_change_and_writes_it_to_history()
    {
        var engine = NewEngine();
        engine.ApplyLamp(_machine, SignalChannels.Run, true);
        var reading = new HeartbeatReading("MC0001", Red: true, Yellow: false, Green: true, null, null, null, 100, -50, "2.3.3", "10.0.0.5");

        var change = engine.ApplyHeartbeat(_machine, reading);

        var correction = Assert.Single(change.LampEvents);
        Assert.Equal(SignalChannels.Stop, correction.LightColor);
        Assert.True(correction.IsOn);
        Assert.Equal(MachineStatuses.Stopped, change.Snapshot.Status);
        Assert.NotNull(change.Heartbeat);
        Assert.Equal(-50, change.Snapshot.WifiRssi);
    }

    [Theory]
    [InlineData(true, true, true, MachineStatuses.Stopped)]
    [InlineData(false, true, true, MachineStatuses.Warning)]
    [InlineData(false, false, true, MachineStatuses.Running)]
    [InlineData(false, false, false, MachineStatuses.Idle)]
    public void Most_urgent_lamp_wins(bool red, bool yellow, bool green, string expected) =>
        Assert.Equal(expected, StateEngine.StatusOf(false, red, yellow, green));

    [Fact]
    public void Removing_a_lamp_switches_its_signal_off_and_records_it()
    {
        var engine = NewEngine();
        engine.ApplyLamp(_machine, SignalChannels.Run, true);
        engine.ApplyLamp(_machine, SignalChannels.Warning, true);
        Assert.Equal(MachineStatuses.Warning, engine.Get(_machine)!.Status);

        // The tower is set up again with only stop and run lamps.
        var change = engine.Configure(_machine, new HashSet<string> { SignalChannels.Stop, SignalChannels.Run });

        Assert.NotNull(change);
        var off = Assert.Single(change.LampEvents);
        Assert.Equal((SignalChannels.Warning, false), (off.LightColor, off.IsOn));
        Assert.Equal(MachineStatuses.Running, change.Snapshot.Status);
        Assert.Null(engine.Configure(_machine, new HashSet<string> { SignalChannels.Stop, SignalChannels.Run }));
    }

    [Fact]
    public void Offline_outranks_every_lamp() =>Assert.Equal(MachineStatuses.Offline, StateEngine.StatusOf(true, true, true, true));
}
