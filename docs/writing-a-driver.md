# Writing a treadmill driver

Tread talks to treadmills through **drivers**. Four come with the app:

| Driver id | For | Where |
|---|---|---|
| `urevo` | Urevo walking pads speaking Urevo's own protocol (Spacewalk E3S / CyberPad, URTM028) | `src/Tread.Drivers.Urevo` |
| `ftms` | Any treadmill implementing the standard Bluetooth Fitness Machine Service properly | `src/Tread.Drivers.Ftms` |
| `simulator` | A virtual pad for demos and development | `src/Tread.Drivers.Simulator` |
| `bridge` | A treadmill reached through a [Tread Bridge](../bridge/README.md) on the network instead of the Mac's Bluetooth | `src/Tread.App/Bridge` |

If your treadmill is not one of those, you can write a driver for it. While you work on it, build it into a `.dll` and
drop it into the app's drivers folder; you need the .NET 10 SDK and nothing else. Once it works, [send it
in](#sending-your-driver-in) so that it ships with the app, or keep it in a repository of your own. This guide walks through it; the
[sample driver](../samples/Tread.Drivers.Sample/SampleDriver.cs) is a working skeleton of about 90 lines to copy.

## What a driver is

A driver is a class implementing `ITreadmillDriver` (in `Tread.Core`, namespace `Tread.Drivers`). It answers three
questions for the app:

1. **Is this device mine?** While the app scans for Bluetooth devices it shows every advertisement to every driver
   (`Match`). The driver answers with a score.
2. **How do I set it up?** Once the user picks a device, the app connects the Bluetooth link and hands it to the
   driver that claimed it, which subscribes to what it needs, does any handshake, and returns a connection.
3. **How do I talk to it?** The connection (`ITreadmillConnection`) turns the device's notifications into
   readings (`TreadmillTelemetry`) and the app's commands (start, pause, end, speed) into writes.

The app does the rest: scanning, reconnecting, watching for a stream that went quiet, recording every walk,
turning counters into steps per minute, showing it all.

## The two classes to write

For a Bluetooth treadmill, derive from **`BleTreadmillDriver`** and implement **`ITreadmillConnection`**.

```csharp
public sealed class MyDriver : BleTreadmillDriver
{
    public override DriverInfo Info { get; } = new("acme", "Acme pad", "Acme walking pads.", DriverTransport.BluetoothLe);

    public override int Match(BleAdvertisement advertisement) => ...;

    protected override Task<ITreadmillConnection> OpenAsync(
        IBlePeripheral peripheral, IReadOnlyList<BleService> services,
        DeviceCandidate device, DriverContext context, CancellationToken cancellationToken) => ...;
}
```

`BleTreadmillDriver` waits for the radio, connects, discovers the services and calls your `OpenAsync`. If
`OpenAsync` throws, it disconnects for you. Once `OpenAsync` returns, the connection owns the peripheral and
disposes it.

- `Info.Id` is stored with every device and walk: short, lower case, and never changed once released.
- The class needs a **public parameterless constructor**: that is how the app creates it.
- The app keeps one instance for its whole life and may call it from any thread.

The connection:

| Member | What it must do |
|---|---|
| `Device` | What the device says about itself, fixed for the connection: name, maker, model, firmware, `TreadmillCapabilities` (speed range and step, what it can do), and `Details` (anything else for the device page: serial number, units, ...). |
| `Latest` / `TelemetryReceived` | One `TreadmillTelemetry` per reading, in order. Handlers must not block. Readings that come before the app has added its handler (during your handshake) must be kept for it: back the event with `TelemetryEvent` (`add => telemetry.Add(value)`, `Raise` for each reading), and stamp each reading with the time its notification arrived. |
| `Disconnected` | Raised **once** when the link is lost or the connection disposed, with the reason when it was not asked for. |
| `StartAsync`, `PauseAsync`, `EndSessionAsync`, `SetSpeedAsync` | Return once the device took the command (or, if it never acknowledges, once it is sent). Throw `TreadmillException` with a message for the user when it did not. `SetSpeedAsync` clamps to the range, rounds to the step, and returns the speed it asked for. |
| `DisposeAsync` | Unsubscribe and disconnect, within a few seconds whatever Bluetooth does. **Leave the belt as it is**: the app decides whether to stop it first. |

Members may be called from any thread. Bluetooth notifications arrive on a background thread, in order.

A connection can also implement **`ITreadmillSwitches`** when the device has settings of its own the app can turn
on and off (see [Optional: the treadmill's own switches](#optional-the-treadmills-own-switches)).

## Liveness: never wait forever, never trust "connected"

A Bluetooth link can look connected long after the treadmill is gone, and a Bluetooth call can simply never come
back. Another walking-pad program recorded nothing for a week because one call on a dead link never returned while
it kept saying "connected". So:

- **Put a time limit on every call on the peripheral**: reads, writes, subscribing, unsubscribing, disposing. In the
  handshake a call that times out fails the connect (`BleException`), and `BleTreadmillDriver` disconnects. Use
  `context.Time` for every timeout, so tests can drive them with a fake clock.
- **A command waits for its acknowledgement with a timeout, and so does its write.** A write that never finishes
  must not keep the next command waiting behind it.
- **Judge the link by the age of the last notification**, not by `IsConnected`. A device that streams once a second
  and has said nothing for a few seconds is in trouble. If it has a way to ask for the stream again, ask (with a time
  limit). If it stays silent, give up: raise `Disconnected` with a `TreadmillException` saying so, and dispose the
  peripheral. The app then reconnects by itself, and loses nothing, because it works from the device's own counters.
- `DisposeAsync` must return within a few seconds even when Bluetooth never answers: bound each step, then abandon
  it.

The Urevo driver asks for its stream again after 5 s of silence and gives up after 15 s
(`UrevoConnection.Liveness.cs`). On macOS the app's Bluetooth layer has its own limits underneath: a request the
device leaves unanswered for 30 s (Bluetooth's own transaction timeout) takes the link down, and every step of
disconnecting gives up after 5 s.

## The telemetry contract

```csharp
new TreadmillTelemetry(Timestamp, State, SpeedKmh, Elapsed, DistanceKm, EnergyKcal, Steps,
                       CountdownSeconds, InclinePercent, HeartRateBpm)
```

- **Timestamp**: `context.Time.GetUtcNow()` when the reading arrived. Always the context's clock, never
  `DateTime.Now`: tests replace it.
- **Units**: km/h, km and kcal, whatever the device's display says. If the device counts in miles, convert.
- **Counters** (`Elapsed`, `DistanceKm`, `EnergyKcal`, `Steps`) are **the device's own session totals**, passed
  on as the device counts them. They grow while the session is open and start from zero when the device opens a
  new one. You do not remember anything across sessions or connections: the app works out what was walked from the
  differences between readings, and recognises a new session when the counters fall back.
  - If the device's counters wrap (16-bit counters do, after some hours), unwrap them within the session.
  - Pass `null` for energy or steps the device does not count. Set `ReportsSteps: false` in the capabilities and
    the app estimates steps from distance and the user's stride.
  - If the device sends no elapsed time or distance at all, count them in the driver (the FTMS driver does).
  - If you know how long the device keeps a paused session before it zeroes its counters (its manual says so),
    set `KeepsPausedSessionFor` on the capabilities (`new TreadmillCapabilities(...) { KeepsPausedSessionFor =
    TimeSpan.FromMinutes(10) }`, as the Urevo driver does). After the app was away, it tells a walk that went on after
    a pause from a new walk that has already counted past the old one. Leave it null when you do not know: the app
    then assumes 30 minutes. A value shorter than the device's real limit makes a walk resumed after a long pause
    count twice.
- **State** (`BeltState`):

  | State | Meaning | Counters |
  |---|---|---|
  | `Idle` | No session open, belt still | mean nothing (send zeros) |
  | `Starting` | Counting down before the belt moves (`CountdownSeconds`) | the session's, unchanged |
  | `Running` | Belt moving | growing |
  | `Stopping` | Belt slowing to a stop | kept |
  | `Paused` | Belt still, session open, can go on | kept |
  | `Unknown` | The device said something you do not understand | — |

  Never drop a reading you cannot place: send it as `Unknown`. A countdown frame that carries no counters should
  repeat the session's last ones; zeros would look like a new session.

## Optional: the treadmill's own switches

Some treadmills keep settings of their own: whether they beep, whether they stop the belt by themselves when nobody
is on it. A connection whose device has such switches also implements `ITreadmillSwitches` (in `Tread.Core`,
`Drivers/DeviceSwitches.cs`); a driver whose devices have none simply does not.

| Member | What it must do |
|---|---|
| `Supported` | The `TreadmillSwitch` values (`Beep`, `AutoPause`) the device has **and answers about right now**. It may start empty and fill in later, or empty again: raise `SupportedChanged` with the new list. |
| `ReadAsync` | Ask the device and return the position of every supported switch. Throw `TreadmillException` when it has none or does not answer. |
| `SetAsync` | Put one switch in a position and return the position the device confirmed. Send nothing when it is already there. |
| `Changed` | Raised whenever a switch is seen in a new position, including when someone changed it on the device itself. |

Be careful with devices whose protocol only *toggles* a setting (the Urevo pads do): read first, toggle only when the
setting differs, confirm with a fresh read, retry at most once, and never toggle without a fresh read just before.
A blind retry flips it back. Muting a pad also silences its countdown before the belt moves; the app should say so.

## Optional: what you know about a model

A treadmill reports little about itself over Bluetooth: a name, maybe a model number, a speed range. Its product page
and manual say much more. A driver that knows some models from their papers also implements `IModelCatalog` (in
`Tread.Core`, `Drivers/ModelProfile.cs`) on the driver class itself (not the connection: it is asked also while the
device is not connected, from what was saved of it):

```csharp
public sealed class MyDriver : BleTreadmillDriver, IModelCatalog
{
    public ModelProfile? Describe(string? model, string name) =>
        model == "X100" ? new ModelProfile("Maker X100", [new("Max speed", "6 km/h"), new("Running surface", "100 × 40 cm")])
        {
            MaxInclinePercent = 3,
            InclineAdjustment = InclineAdjustment.Manual,  // fold-out feet: the device cannot sense it
            LubricationIntervalKm = 200,
            LubricationAdvice = "5-10 ml at the centre of the deck",
            KeepsPausedSessionFor = TimeSpan.FromMinutes(10),
            Source = "the X100 manual",
        } : null;
}
```

Return null for a model you do not know. Everything in a `ModelProfile` is optional except the product name and the
(possibly empty) list of specifications, which are label and value text shown as they are. The app shows the profile
on the device's page below what the user saved and above what the device reported, and uses its typed facts: a
`Manual` incline of a known height is what the user can switch on (the energy of walks then counts the climb), the
lubrication interval drives the reminder (200 km when nobody says), and `KeepsPausedSessionFor` stands in when the
connection's capabilities do not say it. Only write down what you have read in the maker's papers, and say where in
`Source`.

## Match scores

`Match` returns 0 for "not mine". When several drivers claim a device the highest score wins:

| Score | When |
|---|---|
| 100 | Sure: the advertised name or the maker's company id is your model's |
| 50–90 | Likely: a weaker sign, such as only the manufacturer data |
| 10 | Generic: the built-in FTMS driver claims anything advertising service 0x1826 |

So a driver for one maker's devices always beats the generic one, even when the device also advertises FTMS (many
cheap pads do, with a control point that ignores every command). Match is called for every advertisement while
scanning: keep it fast, and never connect from it.

Drivers that find devices themselves (no app Bluetooth: USB, network, virtual) implement `ITreadmillDriver`
directly, return 0 from `Match` and list devices from `DiscoverAsync` (see `SimulatorDriver`).

## Capturing your treadmill's protocol

You need to know three things: which characteristic streams the readings and how to read them, where commands go
and what they look like, and how the device answers. The Urevo driver was built this way:

1. **Scan** and note the advertisement: name, service UUIDs, manufacturer data. This gives you `Match`.
2. **Dump the GATT table**: every service, characteristic and property, and the value of everything readable
   (Device Information 0x180A is a gift: model, firmware, serial).
3. **Listen**: subscribe to every notify/indicate characteristic and log each value in hex with a timestamp while
   you use the treadmill with its own remote. Walk, change speed, pause, resume, end. Note what you did when.
4. **Sniff the official app** if there is one: macOS PacketLogger with Apple's Bluetooth logging profile on an
   iPhone, or Android's "Bluetooth HCI snoop log" opened in Wireshark, shows exactly what the vendor's app writes.
5. **Poke**: send one command at a time (belt clear, hand on the stop button) and record the answer.

Generic tools such as nRF Connect or LightBlue do steps 1–3 and 5. A small console program built on `IBleCentral` does
too, and can write what it hears to a file (the protocol study for the Urevo driver did that; `tools/mac-shell-demo/BleScan.cs`
shows the scan). Keep the captures: they become your test vectors. Write down what you verified and what you
guessed; for the Urevo pad that list is in its driver's comments.

## Testing with a fake peripheral

Everything a driver touches is an interface, so it can be tested without hardware. `tests/Tread.Drivers.Tests` has
`FakeBlePeripheral` and `FakeBleCentral`: a scripted GATT table with values, a record of every write, a way to push
notifications, and an `OnWrite` hook that answers like the device (ack, then stream). Use
`Microsoft.Extensions.TimeProvider.Testing`'s `FakeTimeProvider` as `context.Time` and every timeout and timestamp
becomes deterministic.

```csharp
var time = new FakeTimeProvider();
var pad = new FakeBlePeripheral("dev-1", "SAMPLE-1")
    .WithService(0xFFE0, (0xFFE1, BleCharacteristicProperties.Notify, null),
                         (0xFFE2, BleCharacteristicProperties.Write, null));
var context = new DriverContext(new FakeBleCentral().Add(pad), NullLoggerFactory.Instance, time);

var connection = await new SampleDriver().ConnectAsync(new DeviceCandidate("sample", "dev-1", "SAMPLE-1"), context);
pad.Notify(BleUuid.FromShort(0xFFE1), Convert.FromHexString("01fa002c01e8037b00"));
Assert.Equal(2.5, connection.Latest!.SpeedKmh);
```

Worth a test each: every captured frame decodes to what you saw on the display; malformed frames are rejected; a
whole captured session replayed through the connection gives the right states and counters; commands write the
right bytes; a missing acknowledgement fails with a clear message; losing the link raises `Disconnected` once.

## Installing a compiled driver

1. Reference `Tread.Core` **without bundling it**. In this repository that is

   ```xml
   <ProjectReference Include="..\..\src\Tread.Core\Tread.Core.csproj" Private="false" ExcludeAssets="runtime" />
   ```

   Outside it, build `src/Tread.Core` from the tag of the Tread you run and reference its `Tread.Core.dll` the same way
   (`<Reference Include="Tread.Core" HintPath="..." Private="false" />`). There is none to take out of the app: it is
   one program file with everything inside. A driver that carries its own copy of
   `Tread.Core.dll` would see its own `ITreadmillDriver`, a different type from the app's, and not load.
2. `dotnet build -c Release`. The output folder must hold your driver's `.dll` and no `Tread.Core.dll`.
3. Copy the `.dll` (and any libraries of its own it needs) into
   `~/Library/Application Support/Tread/drivers`, then restart the app.

The app loads every assembly in that folder and creates every public, non-abstract `ITreadmillDriver` with a
public parameterless constructor. Your driver then shows in the app's list of drivers, and its devices in the scan.

**A driver is a program, not a setting.** A `.dll` in the drivers folder runs as you, inside Tread, with Tread's
Bluetooth permission and full control of the treadmill's link. The limits the built-in drivers keep (no firmware or
settings frames, only beep and auto-pause among the switches, no speed to a belt that is not moving) are theirs: a
driver from the folder is bound by nothing but its own code. It can also claim a treadmill a built-in driver knows,
by answering `Match` with a higher score. Install only drivers whose source you have read or whose author you
trust, and keep the folder writable by you alone. Tread logs each file it loads, with its full path and SHA-256, in
`tread.log`.

## Sending your driver in

A driver in this repository ships with the app, so other owners of the treadmill need to install nothing. To make yours
one of the built-in ones:

1. Move it to `src/Tread.Drivers.<Maker>`, one project per maker or protocol, with a plain reference to `Tread.Core`
   (copy `src/Tread.Drivers.Ftms/Tread.Drivers.Ftms.csproj`).
2. Add the project to `Tread.slnx`, and reference it from `src/Tread.App/Tread.App.csproj` and
   `tests/Tread.Drivers.Tests/Tread.Drivers.Tests.csproj`.
3. Register it in `src/Tread.App/TreadHost.cs`, beside the others:
   `services.AddSingleton<ITreadmillDriver, MyDriver>();`
4. Put its tests in `tests/Tread.Drivers.Tests/<Maker>`, replaying your captures.
5. Add it to the table at the top of this page and to the one in the [README](../README.md#treadmills).

What a reviewer looks for, because nobody else may have your treadmill:

- **You tried it on the real thing.** The pull request names the model and firmware and says what you saw working
  (connect, readings, start, pause, end, speed) and what you could not try. "Reads only, commands not tried" is a fine
  first version: say so in the capabilities or refuse the command with a `TreadmillException`.
- **It never guesses with the belt.** It sends only commands you have seen the device take, never frames for firmware
  updates or settings you do not understand, and no speed to a belt that is not moving. Unknown frames are ignored or
  logged, not answered.
- **It claims only its own devices.** `Match` gives 100 for a name or maker's id that is really yours. A driver that
  claims everything with a common service takes treadmills away from the others.
- **Everything has a time limit** (see [Liveness](#liveness-never-wait-forever-never-trust-connected)).
- **The id is final.** It is stored with every walk its users record.
- **Captures carry nobody's identity**: replace serial numbers and Bluetooth addresses with made-up ones.
- **The knowledge is yours to give.** Write down what you measured. Do not copy code out of the maker's app.

## Worked example: the Urevo driver

`src/Tread.Drivers.Urevo` is a complete driver for a device with a vendor protocol. Read it in this order.

**`UrevoProtocol.cs` — the codec, no I/O.** Frames are `02 <type> <payload> <ck> 03` with
`ck = (sum & 0xFF) ^ 0x5A`. Which bytes the sum covers depends on the firmware (`UrevoChecksum.cs`): on the URTM028
the 19-byte status frame sums `frame[2..17)` and every other frame `frame[1..len-2)`; the URTM030 sums from the type
byte everywhere; the E1L / URTM041 sums its status frames from the leading 02. Replies to queries and commands sum
from the type byte on all of them. The rules are picked from the model name; for a model the driver does not know,
it learns them from the pad's status frames, keeping the rule that validates three frames in a row (never "whichever
fits" frame by frame). There is no byte stuffing, so each notification is exactly one frame, told apart by its
length: `Parse` returns a `UrevoStatus` (idle 5 bytes, countdown 6, full 19), `UrevoLimits`, `UrevoConfig`,
`UrevoSwitchReport`, `UrevoAck` or `UrevoOtherFrame`, or null for anything malformed. Command builders sit next to
the parser, and they are all the driver can send: there is deliberately no builder for the units, light or
half-screen toggles or for the firmware-update (0x10) frames, and `IsSafeToSend` refuses them before any write.
Keeping the codec pure is what lets every frame of the captures be a one-line test.

**States.** `00` idle, `02` countdown, `03` running, `04` slowing down (`Stopping`), `0A` stopped with the session
kept (`Paused`). `01` (a summary the pad shows for a few seconds after a session ends) and `06` mean the session is
over: `Idle`, and their counters are not passed on.

**Units.** The pad counts in tenths of its own display unit, and it does not say which. The driver asks the pad for
its top speed (`50 02` → limits reply) and compares it with the FTMS Supported Speed Range (0x2AD4), which the
spec fixes at 0.01 km/h. Whichever reading — km/h or mph — is closer wins (`UrevoProtocol.InferUnits`). Telemetry
is then always km/h and km.

**`UrevoDriver.cs` — match and handshake.** `Match` gives 100 for names starting `URTM` or containing `urevo`, 90
for manufacturer data starting with Urevo's company bytes `54 50`. `OpenAsync` requires FFF1 (notify) and FFF2
(write), reads Device Information and 0x2AD4, subscribes FFF1, writes `51` (start the 1 Hz stream), `50 02`
(limits) and `50 03` (what the pad can do: auto-pause, mute, whether it counts steps), and waits up to 1.5 s for the
answers; a pad that does not answer `50 03` is not an error, its features are just unknown. Status frames that
arrive before the limits are held by `UrevoInbox` and handed to the connection once the units are known, so nothing
is lost. Energy comes from the status frames on the URTM028 (tenths of a kcal); on models whose frames carry none,
from FTMS Treadmill Data (0x2ACD) when the pad notifies it. Every call here has a time limit.

**`UrevoConnection.cs` — readings and commands.**
- Every status frame becomes one reading stamped with `context.Time`.
- Commands go one at a time, because the pad's acks say which command they answer but not which write. The ack is
  armed *before* writing: on Bluetooth the notification can arrive before the write's own confirmation. No ack
  within 2 s means the pad did not take it (it ignores commands in standby), and the user is told to wake it. The
  write itself is bounded too.
- `StartAsync` from idle sends `53 01`; from paused it sends `53 09` (resume), because `53 01` does nothing from
  paused. Both measured on a real URTM028.
- `EndSessionAsync` pauses a moving belt and waits for `Paused` before ending: the pad only ends a still session.
- `SetSpeedAsync` refuses while idle, because the pad would ack and ignore it.
- `CounterUnwrap` keeps steps, energy and duration continuous when the pad's 16-bit counters wrap.
- Frames it does not understand are logged once per kind at Information, with their bytes: that is how new firmware
  behaviour shows up. Status bytes 13..16, still unexplained, go to the debug log when they change.

**`UrevoConnection.Liveness.cs`** — 5 s without a notification: `51` again; 15 s: "The treadmill stopped
answering.", and the peripheral is disposed so that the app reconnects.

**`UrevoConnection.Switches.cs`** — `ITreadmillSwitches` for beep and auto-pause, offered when the `50 03` reply
says the pad has them and the pad has answered `40 02`. The URTM028 did not answer `40 02` while its belt was
running, so the driver asks again while the belt is still, at most once a minute. `40 03` toggles; reports the pad
sends by itself (its remote has a Mute key) update the switches.

**Tests.** `tests/Tread.Drivers.Tests/Urevo` replays the real captures (`Fixtures/vectors.json`,
`Fixtures/traces.json`) through the codec and through a connection on a `FakeUrevoPad`, which answers the
handshake, acks commands and keeps switches like the real pad; silence, stuck writes and a Bluetooth stack that
never answers are played on a `FakeTimeProvider`.

For a driver without a vendor protocol, `src/Tread.Drivers.Ftms` shows the other common shape: standard
characteristics, a control point with indications, and a belt state worked out from several sources.
