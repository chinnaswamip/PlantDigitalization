using PlantDigitalization.Modules.MachineMonitoring.Domain;
using PlantDigitalization.Modules.MachineMonitoring.Engine;
using PlantDigitalization.Modules.MachineMonitoring.Machines;

namespace PlantDigitalization.Tests;

public class TopicMapTests
{
    private static Machine M(int n, string? hb, params (string Color, string Signal, string Topic)[] lamps) => new()
    {
        MachineNumber = n, DisplayName = $"M{n}", HeartbeatTopic = hb,
        Lamps = lamps.Select((l, i) => new MachineLamp { Position = i + 1, Color = l.Color, Signal = l.Signal, Topic = l.Topic }).ToList(),
    };

    // The YKK towers: red for stopped on lamp1, amber for running on lamp2.
    private static Machine TwoLamp(int n, string device, string? hb = null) => M(n, hb,
        (LampColors.Red, LampSignals.Stopped, $"Tracium/{device}/lamp1/status"),
        (LampColors.Amber, LampSignals.Running, $"Tracium/{device}/lamp2/status"));

    [Fact]
    public void Routes_lamp_topics_case_sensitively()
    {
        var m = TwoLamp(1, "MC0001");
        var map = TopicMap.Build(new[] { m });

        Assert.True(map.TryResolveLamp("Tracium/MC0001/lamp1/status", out var id, out var channel));
        Assert.Equal(m.Id, id);
        Assert.Equal(SignalChannels.Stop, channel);
        Assert.False(map.TryResolveLamp("tracium/MC0001/lamp1/status", out _, out _));
    }

    [Fact]
    public void A_lamp_is_tracked_by_what_it_means_not_its_colour()
    {
        var m = TwoLamp(1, "MC0001");
        var map = TopicMap.Build(new[] { m });

        Assert.True(map.TryResolveLamp("Tracium/MC0001/lamp2/status", out _, out var channel));
        Assert.Equal(SignalChannels.Run, channel);
        Assert.Equal(new HashSet<string> { SignalChannels.Stop, SignalChannels.Run }, map.ChannelsOf(m.Id));
    }

    [Fact]
    public void A_two_lamp_tower_reads_only_its_own_heartbeat_fields()
    {
        var m = TwoLamp(1, "MC0000");
        var map = TopicMap.Build(new[] { m });

        Assert.Equal("lamp1", map.LampSlot(m.Id, SignalChannels.Stop));
        Assert.Equal("lamp2", map.LampSlot(m.Id, SignalChannels.Run));
        // The controller's spare third input is never read as a warning.
        Assert.Null(map.LampSlot(m.Id, SignalChannels.Warning));
        Assert.False(map.TryResolveLamp("Tracium/MC0000/lamp3/status", out _, out _));
        Assert.True(map.TryResolveDevice("mc0000", out _));
    }

    [Fact]
    public void Ignores_a_heartbeat_topic_that_belongs_to_another_controller()
    {
        var m = TwoLamp(3, "MC0003", hb: "Tracium/MC0001/heartbeat");
        var map = TopicMap.Build(new[] { m });

        Assert.False(map.TryResolveHeartbeat("Tracium/MC0001/heartbeat", out _));
        Assert.True(map.TryResolveHeartbeat("Tracium/MC0003/heartbeat", out var id));
        Assert.Equal(m.Id, id);
        Assert.Contains(map.Warnings, w => w.Contains("another controller"));
    }

    [Fact]
    public void Skips_inactive_machines()
    {
        var m = TwoLamp(4, "MC0004");
        m.IsActive = false;
        Assert.Equal(0, TopicMap.Build(new[] { m }).LampTopicCount);
    }

    [Fact]
    public void Old_two_lamp_machines_become_red_stopped_and_amber_running()
    {
        var lamps = MachineLampDefaults.FromLegacy(2, "Tracium/MC0002/lamp1/status", "Tracium/MC0002/lamp3/status", "Tracium/MC0002/lamp2/status");

        Assert.Collection(lamps,
            l => { Assert.Equal((1, LampColors.Red, LampSignals.Stopped, "Tracium/MC0002/lamp1/status"), (l.Position, l.Color, l.Signal, l.Topic)); },
            l => { Assert.Equal((2, LampColors.Amber, LampSignals.Running, "Tracium/MC0002/lamp2/status"), (l.Position, l.Color, l.Signal, l.Topic)); });
    }

    [Fact]
    public void Old_three_lamp_machines_keep_the_lamp3_rule_for_a_missing_green_topic()
    {
        var lamps = MachineLampDefaults.FromLegacy(3, "tracium/MC0005/lamp1/status", "tracium/MC0005/lamp2/status", null);

        Assert.Equal(new[] { LampSignals.Stopped, LampSignals.Warning, LampSignals.Running }, lamps.Select(l => l.Signal));
        Assert.Equal("tracium/MC0005/lamp3/status", lamps[2].Topic);
    }
}

public class HeartbeatParserTests
{
    private const string Sample = "machine_id=MC0005,uptime=1266,wifi_rssi=-45,firmware=2.3.3,ip=192.168.1.6,lamp1=ON,lamp2=OFF,lamp3=OFF,blink1=NO,blink2=YES,blink3=NO";

    [Fact]
    public void Parses_the_firmware_2_3_3_payload()
    {
        var r = HeartbeatParser.Read(HeartbeatParser.ParseFields(Sample), "lamp1", "lamp2", "lamp3");

        Assert.Equal("MC0005", r.DeviceId);
        Assert.Equal(1266, r.UptimeSeconds);
        Assert.Equal(-45, r.WifiRssi);
        Assert.Equal("2.3.3", r.Firmware);
        Assert.Equal("192.168.1.6", r.IpAddress);
        Assert.True(r.Red);
        Assert.False(r.Yellow);
        Assert.True(r.YellowBlinking);
    }

    [Fact]
    public void Unreadable_lamp_is_null_not_off()
    {
        var r = HeartbeatParser.Read(HeartbeatParser.ParseFields("lamp1=MAYBE"), "lamp1", "lamp2", "lamp3");
        Assert.Null(r.Red);
        Assert.Null(r.Green);
    }

    [Fact]
    public void A_channel_without_a_lamp_is_not_reported()
    {
        var r = HeartbeatParser.Read(HeartbeatParser.ParseFields(Sample), "lamp1", null, "lamp2");
        Assert.Null(r.Yellow);
        Assert.Null(r.YellowBlinking);
        Assert.False(r.Green);
    }

    [Theory]
    [InlineData("LAMP_ON", true)]
    [InlineData("lamp_off", false)]
    [InlineData("ON", null)]
    public void Lamp_payloads(string payload, bool? expected) => Assert.Equal(expected, HeartbeatParser.ReadLampPayload(payload));
}
