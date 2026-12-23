using Tread.Bluetooth;
using Tread.Drivers.Urevo;

namespace Tread.Drivers.Tests.Urevo;

/// <summary>Connecting, commands and their acks, units, counter wraps and losing the link.</summary>
public sealed class UrevoConnectionTests
{
    private readonly FakeUrevoPad pad = new();

    private static readonly byte[] Running25 = Frames.Status(Frames.Running, 25, 100, 10, 50, 150);

    [Fact]
    public async Task Connect_reads_what_the_pad_says_about_itself()
    {
        await using var connection = await pad.ConnectAsync();

        var device = connection.Device;
        Assert.Equal(("URTM028", "UREVO", "URTM028", "V90.08.15"), (device.Name, device.Manufacturer, device.Model, device.Firmware));
        Assert.Equal(new TreadmillCapabilities(1.0, 6.0, 0.1) { KeepsPausedSessionFor = TimeSpan.FromMinutes(10) }, device.Capabilities);
        Assert.Equal("0102030405060708090", device.Details!["Serial number"]);
        Assert.Equal("km/h", device.Details["Units"]);
        // From DIS System ID, since this driver instance never saw the advertisement.
        Assert.Equal("54:50:00:11:22:33", device.Details["Hardware ID"]);
        Assert.True(pad.Peripheral.IsSubscribed(FakeUrevoPad.Status));
        Assert.Equal(["02510b03", "0250020803", "0250030903"], pad.Commands);
    }

    [Fact]
    public async Task Hardware_id_comes_from_the_advertisement_when_it_was_seen()
    {
        byte[] manufacturerData = [0x54, 0x50, 0x00, 0x11, 0x22, 0x34, 0x01, 0x02];
        Assert.Equal(100, pad.Driver.Match(new BleAdvertisement(pad.Peripheral.DeviceId, "URTM028", -61, [], manufacturerData, true)));

        await using var connection = await pad.ConnectAsync();
        Assert.Equal("54:50:00:11:22:34", connection.Device.Details!["Hardware ID"]);
    }

    [Theory]
    [InlineData("URTM028", null, 100)]
    [InlineData("urtm041", null, 100)]
    [InlineData("My UREVO pad", null, 100)]
    [InlineData(null, "545000112233", 90)]
    [InlineData("Treadmill", "5450", 90)]
    [InlineData("KS-ST-A1P", "0001", 0)]
    [InlineData(null, null, 0)]
    public void Match_scores(string? name, string? manufacturerHex, int expected)
    {
        var data = manufacturerHex is null ? ReadOnlyMemory<byte>.Empty : Convert.FromHexString(manufacturerHex);
        Assert.Equal(expected, new UrevoDriver().Match(new BleAdvertisement("id", name, -60, [BleUuid.FromShort(0x1826)], data, true)));
    }

    [Fact]
    public async Task A_device_without_the_pad_service_is_refused_and_disconnected()
    {
        var other = new FakeUrevoPad(withPadService: false);
        await Assert.ThrowsAsync<TreadmillException>(other.ConnectAsync);
        Assert.True(other.Peripheral.Disposed);
    }

    [Fact]
    public async Task Status_frames_before_the_limits_reply_are_kept_and_read_once_the_units_are_known()
    {
        pad.StatusOnSubscribe.Add(Frames.Status(Frames.Running, 25, 10, 1, 5, 12));
        pad.StatusOnSubscribe.Add(Frames.Status(Frames.Running, 25, 11, 2, 6, 14));

        await using var connection = await pad.ConnectAsync();

        Assert.Equal((2.5, TimeSpan.FromSeconds(11), 0.02, 14), (connection.Latest!.SpeedKmh, connection.Latest.Elapsed, connection.Latest.DistanceKm, connection.Latest.Steps!.Value));
    }

    [Fact]
    public async Task Every_reading_from_the_first_millisecond_reaches_the_app_with_the_time_it_came()
    {
        // The pad streams as soon as it is asked to, and does not answer 50 03: the handshake waits its whole window.
        var subscribed = pad.Time.GetUtcNow();
        pad.StatusOnSubscribe.Add(Frames.Status(Frames.Running, 25, 10, 1, 5, 12));
        pad.StatusOnSubscribe.Add(Frames.Status(Frames.Running, 25, 11, 2, 6, 14));
        pad.ConfigReply = null;
        var connecting = pad.ConnectAsync();
        for (var i = 0; !connecting.IsCompleted && i < 100; i++)
        {
            pad.Time.Advance(TimeSpan.FromMilliseconds(100));
            await Task.Delay(1);
        }
        await using var connection = await connecting;
        // The app takes a moment to save the device and set up its recorder; the pad goes on meanwhile.
        pad.Time.Advance(TimeSpan.FromMilliseconds(300));
        pad.Push(Frames.Status(Frames.Running, 25, 12, 3, 7, 16));
        var arrived = pad.Time.GetUtcNow();

        var seen = new List<TreadmillTelemetry>();
        connection.TelemetryReceived += seen.Add;
        pad.Push(Frames.Status(Frames.Running, 25, 13, 4, 8, 18));

        Assert.Equal([10.0, 11, 12, 13], seen.Select(r => r.Elapsed.TotalSeconds));
        Assert.Equal([subscribed, subscribed, arrived, arrived], seen.Select(r => r.Timestamp));
        Assert.All(seen, r => Assert.Equal(BeltState.Running, r.State));
    }

    [Fact]
    public async Task Imperial_pad_is_read_in_km()
    {
        // A pad whose limits are 0.6-3.8 mph; FTMS says 0.97-6.12 km/h.
        var imperial = new FakeUrevoPad(ftmsSpeedRange: [0x61, 0x00, 0x64, 0x02, 0x10, 0x00])
        {
            LimitsReply = [0x02, 0x50, 0x02, 38, 6, (0x50 + 0x02 + 38 + 6) ^ 0x5A, 0x03],
        };
        await using var connection = await imperial.ConnectAsync();

        Assert.Equal("mph", connection.Device.Details!["Units"]);
        Assert.Equal(new TreadmillCapabilities(0.97, 6.12, 0.16) { KeepsPausedSessionFor = TimeSpan.FromMinutes(10) }, connection.Device.Capabilities);

        imperial.Push(Frames.Status(Frames.Running, 25, 3600, 100, 1234, 5000));
        Assert.Equal((4.02, 1.609, 123.4), (connection.Latest!.SpeedKmh, connection.Latest.DistanceKm, connection.Latest.EnergyKcal!.Value));

        // 4.0 km/h is 2.49 mph: the pad takes 2.5 mph, which is 4.02 km/h.
        Assert.Equal(4.02, await connection.SetSpeedAsync(4.0));
        Assert.Equal("0253021900" + "34" + "03", imperial.Commands[^1]);
    }

    [Fact]
    public async Task No_limits_reply_means_metric_after_a_second_and_a_half()
    {
        pad.LimitsReply = null;
        var connecting = pad.ConnectAsync();
        Assert.False(connecting.IsCompleted);
        pad.Time.Advance(TimeSpan.FromMilliseconds(1500));
        await using var connection = await connecting;
        Assert.Equal("km/h", connection.Device.Details!["Units"]);
        Assert.Equal(new TreadmillCapabilities(1.0, 6.0, 0.1) { KeepsPausedSessionFor = TimeSpan.FromMinutes(10) }, connection.Device.Capabilities);
    }

    [Fact]
    public async Task A_command_without_an_ack_fails_after_two_seconds()
    {
        await using var connection = await pad.ConnectAsync();
        pad.AcksCommands = false;
        pad.Push(Running25);

        var pausing = connection.PauseAsync();
        pad.Time.Advance(TimeSpan.FromMilliseconds(1999));
        Assert.False(pausing.IsCompleted);
        pad.Time.Advance(TimeSpan.FromMilliseconds(1));

        var error = await Assert.ThrowsAsync<TreadmillException>(() => pausing);
        Assert.Equal(UrevoConnection.NotTakenMessage, error.Message);
    }

    [Fact]
    public async Task An_ack_for_another_command_does_not_count()
    {
        await using var connection = await pad.ConnectAsync();
        pad.AcksCommands = false;
        pad.Push(Running25);

        var pausing = connection.PauseAsync();
        pad.Push(UrevoProtocol.EndSession());
        pad.Push(Running25);
        Assert.False(pausing.IsCompleted);
        pad.Push(UrevoProtocol.Pause());
        await pausing;
    }

    [Fact]
    public async Task The_ack_may_arrive_before_the_write_is_confirmed()
    {
        await using var connection = await pad.ConnectAsync();
        pad.Push(Running25);
        var writeConfirmed = new TaskCompletionSource();
        pad.Peripheral.OnWrite = (_, value) =>
        {
            pad.Push(Running25);
            pad.Push(value); // the echo, then the write's own confirmation later
            return writeConfirmed.Task;
        };

        var setting = connection.SetSpeedAsync(2.5);
        Assert.False(setting.IsCompleted);
        writeConfirmed.SetResult();
        Assert.Equal(2.5, await setting);
    }

    [Fact]
    public async Task Commands_go_one_at_a_time()
    {
        await using var connection = await pad.ConnectAsync();
        pad.Push(Running25);
        pad.AcksCommands = false;

        var first = connection.SetSpeedAsync(3.0);
        var second = connection.SetSpeedAsync(3.5);
        Assert.Equal("0253021e002903", pad.Commands[^1]);

        pad.Push(Convert.FromHexString("0253021e002903"));
        await first;
        // Both are speed commands: the second goes out only now, and its own ack completes it.
        await Eventually.True(() => pad.Commands.Length == 5);
        Assert.Equal("02530223002203", pad.Commands[^1]);
        pad.Push(Convert.FromHexString(pad.Commands[^1]));
        Assert.Equal(3.5, await second);
    }

    [Theory]
    [InlineData(10.0, 6.0, "0253023c00cb03")]
    [InlineData(0.04, 1.0, "0253020a000503")]
    [InlineData(2.47, 2.5, "02530219003403")]
    [InlineData(2.44, 2.4, "02530218003703")]
    public async Task Set_speed_clamps_and_rounds_to_the_pad(double asked, double applied, string written)
    {
        await using var connection = await pad.ConnectAsync();
        pad.Push(Running25);
        Assert.Equal(applied, await connection.SetSpeedAsync(asked));
        Assert.Equal(written, pad.Commands[^1]);
    }

    [Fact]
    public async Task Set_speed_while_idle_is_refused_without_writing()
    {
        await using var connection = await pad.ConnectAsync();
        pad.Push(Frames.Idle);
        await Assert.ThrowsAsync<TreadmillException>(() => connection.SetSpeedAsync(3.0));
        Assert.Equal(3, pad.Commands.Length);
    }

    [Theory]
    [InlineData(Frames.Paused)]
    [InlineData(Frames.Stopping)]
    public async Task Set_speed_while_paused_or_slowing_down_is_refused_without_writing(byte state)
    {
        // Whether 53 02 resumes a paused belt or cancels a slow-down is not known: it is not sent then.
        await using var connection = await pad.ConnectAsync();
        pad.Push(Frames.Status(state, 0, 100, 10, 50, 150));
        await Assert.ThrowsAsync<TreadmillException>(() => connection.SetSpeedAsync(3.0));
        Assert.Equal(3, pad.Commands.Length);
    }

    [Fact]
    public async Task Start_from_paused_resumes_the_session()
    {
        // Measured on a real E3S: 53 01 does nothing from paused, 53 09 is acked and the pad counts down.
        await using var connection = await pad.ConnectAsync();
        pad.Push(Frames.Status(Frames.Paused, 0, 100, 10, 50, 150));
        await connection.StartAsync();
        Assert.Equal("0253090603", pad.Commands[^1]);
    }

    [Fact]
    public async Task Start_from_paused_falls_back_to_the_start_command_when_resume_is_not_taken()
    {
        await using var connection = await pad.ConnectAsync();
        pad.UnknownCommands.Add(UrevoProtocol.ResumeCommand);
        pad.Push(Frames.Status(Frames.Paused, 0, 100, 10, 50, 150));

        var starting = connection.StartAsync();
        Assert.Equal("0253090603", pad.Commands[^1]);
        pad.Time.Advance(UrevoConnection.AckTimeout);
        await starting;
        Assert.Equal("02530100000000000000000e03", pad.Commands[^1]);
    }

    [Fact]
    public async Task Start_from_idle_opens_a_session()
    {
        await using var connection = await pad.ConnectAsync();
        pad.Push(Frames.Idle);
        await connection.StartAsync();
        Assert.Equal("02530100000000000000000e03", pad.Commands[^1]);
    }

    [Fact]
    public async Task End_session_while_running_pauses_waits_for_the_belt_then_ends()
    {
        await using var connection = await pad.ConnectAsync();
        pad.Push(Running25);

        var ending = connection.EndSessionAsync();
        Assert.Equal("02530a0703", pad.Commands[^1]);
        pad.Push(Frames.Status(Frames.Stopping, 13, 101, 10, 50, 151));
        pad.Push(Frames.Status(Frames.Stopping, 0, 101, 10, 50, 152));
        Assert.False(ending.IsCompleted);

        pad.Push(Frames.Status(Frames.Paused, 0, 101, 10, 50, 152));
        await ending;
        Assert.Equal(["02530a0703", "0253030c03"], pad.Commands[^2..]);
    }

    [Fact]
    public async Task Two_ends_at_once_both_finish_when_the_belt_stops()
    {
        await using var connection = await pad.ConnectAsync();
        pad.Push(Running25);

        // End pressed in the page and in the menu bar view at once.
        var first = connection.EndSessionAsync();
        var second = connection.EndSessionAsync();
        pad.Push(Frames.Status(Frames.Paused, 0, 101, 10, 50, 152));
        await first.WaitAsync(TimeSpan.FromSeconds(5));
        await second.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("0253030c03", pad.Commands[^1]);
    }

    [Fact]
    public async Task End_session_fails_when_the_belt_does_not_stop_in_ten_seconds()
    {
        await using var connection = await pad.ConnectAsync();
        pad.Push(Running25);

        var ending = connection.EndSessionAsync();
        // The pad keeps streaming, still running.
        for (var second = 0; second < 10; second++)
        {
            pad.Time.Advance(TimeSpan.FromSeconds(1));
            pad.Push(Running25);
        }
        await Assert.ThrowsAsync<TreadmillException>(() => ending);
        Assert.Equal("02530a0703", pad.Commands[^1]);
    }

    [Fact]
    public async Task End_session_while_idle_does_nothing()
    {
        await using var connection = await pad.ConnectAsync();
        pad.Push(Frames.Idle);
        await connection.EndSessionAsync();
        Assert.Equal(3, pad.Commands.Length);
    }

    [Fact]
    public async Task Steps_that_wrap_keep_counting()
    {
        await using var connection = await pad.ConnectAsync();
        pad.Push(Frames.Status(Frames.Running, 25, 40000, 1000, 60000, 65530));
        pad.Push(Frames.Status(Frames.Running, 25, 40001, 1000, 60001, 4));
        Assert.Equal(65540, connection.Latest!.Steps);
        pad.Push(Frames.Status(Frames.Running, 25, 40002, 1000, 60002, 6));
        Assert.Equal(65542, connection.Latest!.Steps);
    }

    [Fact]
    public async Task Energy_and_duration_that_wrap_keep_counting()
    {
        await using var connection = await pad.ConnectAsync();
        pad.Push(Frames.Status(Frames.Running, 25, 65535, 5000, 65535, 100));
        pad.Push(Frames.Status(Frames.Running, 25, 0, 5000, 3, 101));
        Assert.Equal((TimeSpan.FromSeconds(65536), 6553.9), (connection.Latest!.Elapsed, connection.Latest.EnergyKcal!.Value));
    }

    [Fact]
    public async Task A_small_drop_is_not_a_wrap()
    {
        await using var connection = await pad.ConnectAsync();
        pad.Push(Frames.Status(Frames.Running, 25, 100, 10, 50, 1595));
        pad.Push(Frames.Status(Frames.Running, 25, 101, 10, 50, 1594));
        Assert.Equal(1594, connection.Latest!.Steps);
    }

    [Fact]
    public async Task A_new_session_forgets_the_wrap()
    {
        await using var connection = await pad.ConnectAsync();
        pad.Push(Frames.Status(Frames.Running, 25, 40000, 1000, 100, 65530));
        pad.Push(Frames.Status(Frames.Running, 25, 40001, 1000, 100, 4));
        pad.Push(Frames.Idle);
        pad.Push(Frames.Status(Frames.Running, 10, 0, 0, 0, 0));
        Assert.Equal(0, connection.Latest!.Steps);

        // Also when the pad opens a new session straight from paused: duration falls back to zero.
        pad.Push(Frames.Status(Frames.Running, 25, 40000, 1000, 100, 65530));
        pad.Push(Frames.Status(Frames.Running, 25, 40001, 1000, 100, 4));
        pad.Push(Frames.Status(Frames.Running, 10, 1, 0, 0, 1));
        Assert.Equal(1, connection.Latest!.Steps);
    }

    [Fact]
    public async Task Every_reading_is_stamped_with_the_context_clock()
    {
        await using var connection = await pad.ConnectAsync();
        pad.Time.Advance(TimeSpan.FromSeconds(42));
        pad.Push(Running25);
        Assert.Equal(pad.Time.GetUtcNow(), connection.Latest!.Timestamp);
    }

    [Fact]
    public async Task Losing_the_link_is_reported_once_and_fails_the_command_in_flight()
    {
        var connection = await pad.ConnectAsync();
        var reasons = new List<Exception?>();
        connection.Disconnected += reasons.Add;
        pad.AcksCommands = false;
        pad.Push(Running25);

        var pausing = connection.PauseAsync();
        var lost = new BleException("Link lost.");
        pad.Peripheral.Drop(lost);
        var error = await Assert.ThrowsAsync<TreadmillException>(() => pausing);
        Assert.Same(lost, error.InnerException);
        await Assert.ThrowsAsync<TreadmillException>(() => connection.StartAsync());

        await connection.DisposeAsync();
        Assert.Equal([lost], reasons);
    }

    [Fact]
    public async Task Dispose_unsubscribes_and_disconnects_without_touching_the_belt()
    {
        var connection = await pad.ConnectAsync();
        var reasons = new List<Exception?>();
        connection.Disconnected += reasons.Add;
        pad.Push(Running25);
        var written = pad.Commands.Length;

        await connection.DisposeAsync();

        Assert.False(pad.Peripheral.IsSubscribed(FakeUrevoPad.Status));
        Assert.True(pad.Peripheral.Disposed);
        Assert.Equal(written, pad.Commands.Length);
        Assert.Equal([null], reasons);
    }
}
