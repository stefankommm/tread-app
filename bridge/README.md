# Tread Bridge

A small Wi-Fi device that sits beside the treadmill and keeps its Bluetooth link, so the Mac does not have to. It
passes every reading on to Tread over the network and, while Tread cannot be reached (the Mac is off, asleep or
away), keeps the readings in its own flash and hands them over when Tread is back. A walk is recorded whether or not
the computer was there for it.

```
walking pad  ──Bluetooth LE──▶  bridge (ESP32-S3)  ──Wi-Fi, WebSocket──▶  Tread
                                 keeps readings in flash                   records them, sends belt commands back
```

The hardware is an [M5Stack AtomS3 Lite](https://docs.m5stack.com/en/core/AtomS3%20Lite) (ESP32-S3, 8 MB flash, one
RGB light, one button), powered from any USB charger. The firmware is in [`firmware/`](firmware); Tread's side is
`src/Tread.App/Bridge` and the route in `src/Tread.App/Api/BridgeApi.cs`.

**State:** built and run against a real URTM028: linking, live readings and the pause command through the
bridge, and a 150 s walk kept in flash across a restart of the bridge and recorded by Tread at the time it was walked.
That walk was made up by a test build (see [Testing](#testing)); a real walk made while Tread was away has not been
recorded through it yet. Starting the belt and setting a speed go the same way as pause and are covered by Tread's
tests against a fake bridge, not yet tried on the pad.

## What it does and does not

- Talks to **Urevo pads** in their own protocol (the same one as `src/Tread.Drivers.Urevo`, ported to C++ in
  `firmware/src/urevo.cpp`): the URTM028 it was tried on, and by the same rules the URTM030 and E1L / URTM041, which
  were not tried. Pads of other makers (plain FTMS) show in its scan but cannot be chosen usefully yet.
- Start, pause, end and speed from Tread work through it. The pad's own switches (beep, auto-pause) are not passed
  on: with a bridge, Tread does not offer them.
- On the pads whose status frames carry no energy (URTM030, E1L), energy is not reported.
- A pad takes **one Bluetooth connection at a time**. While the bridge holds it, neither Tread on the Mac nor the
  phone's app can connect to it directly, and the other way round.
- Tread saves a treadmill reached through a bridge as a device of its own (driver `bridge`, identified by the pad's
  Bluetooth address), separate from the same pad connected directly (driver `urevo`). Do not record one walk partly
  through the bridge and partly directly: each device keeps its own place in the pad's counters, and the part seen by
  both would count twice.
- The link to Tread is plain `ws://`, for the local network. There is no TLS yet, so it is not for the internet as
  it is.

## Setting it up

1. **Flash it** (once; see [Building](#building)).
2. **Wi-Fi.** With no network to join, the bridge opens one of its own, `Tread-Bridge-XXXX` (open). Join it, open
   <http://192.168.4.1>, and give it your network's name and password. The ESP32 only sees **2.4 GHz** networks: a
   router that names its two bands differently needs the 2.4 GHz name. After that the page is at
   <http://tread-bridge.local> (or the address your router gave it).
3. **Tread.** In Tread, switch on receiving from the network (Settings → sources, or start it once with
   `--lan-ingest on`) and start it again: it then listens on port 5742. On the bridge's page, under *Tread*, enter
   `ws://<the Mac's address>:5742` and the token Tread shows for sending steps (the ingest token: the bridge uses
   the same one).
4. **The treadmill.** Disconnect Tread (and the phone's app) from the pad, switch the pad on, press *Scan for
   treadmills* on the bridge's page and choose it.
5. In Tread's Devices page, scan: the pad shows as found by "Tread Bridge". Connect to it once. From then on Tread
   connects to it by itself whenever the bridge is there.

The same can be done over USB: the bridge reads one line of JSON at a time on its serial port (115200 baud) and
answers with one. `{"op":"status"}` prints everything; `wifi`, `server`, `scan`, `pad`, `forget`, `device` and
`restart` take the same fields as the page's forms (`firmware/src/main.cpp`, `run`). The serial port asks for no
password, so it is also the way back in when the page's password is forgotten.

### The page

One page, served by the bridge itself, nothing loaded from elsewhere. It shows the chain (treadmill → bridge → Wi-Fi
→ Tread) and where it is broken, the pad's live reading, how many readings wait for Tread, and has the forms for the
Wi-Fi, Tread's address and token, the treadmill, the bridge's name and an optional password (user name `admin`). The
belt cannot be started from it, on purpose: it has no login by default, and a belt is not to be started by whoever
is on the Wi-Fi. Set the password if others use your network: without one, anyone on it can point the bridge at
another server.

### The light and the button

| Light | Meaning |
|---|---|
| blue, breathing | no Wi-Fi (the setup network comes up after 30 s) |
| amber | on Wi-Fi, no treadmill linked |
| purple | treadmill linked, Tread away: readings are being kept |
| green | all well |
| green, breathing | walking |

Hold the button for three seconds (the light turns white) to bring the setup network up for ten minutes.

## How readings are kept

Every status frame of the pad (one a second) becomes a 28-byte reading stamped with the time it arrived (the clock is
set from the network, or from Tread when no time server answers). Readings wait in a spool
(`firmware/src/spool.cpp`):

- While Tread takes them as they come, they stay in memory and never touch the flash.
- While it does not, they are written to LittleFS within 20 seconds, in segment files of 1,024 readings, and stay
  there across restarts and power cuts until Tread has acknowledged them. Readings that say nothing new (a paused or
  idle pad repeats itself every second) are thinned to one in 10 s, an idle pad's to one in 5 minutes.
- The flash holds about 40,000 readings: some 11 hours of walking. Past that the oldest are dropped, and the page
  says how many.
- A reading taken before the clock was ever set waits in memory until it is (it cannot be placed in time before);
  only the last 400 such readings are kept, and they do not survive a restart.

Tread records them through the same path as a directly connected pad's: each reading goes to the session tracker
with its own time, so a walk from this morning is stored this morning. A reading sent twice (the bridge restarted
before it stored an acknowledgement) is told by its time and recorded once.

## The protocol

The bridge opens a WebSocket to `ws://<tread>:5742/api/bridge/v1/link` with `Authorization: Bearer <ingest token>`
and keeps it open. Messages are JSON text, one object each, told apart by `t`.

| From | Message | Meaning |
|---|---|---|
| bridge | `{"t":"hello","v":1,"id":"<12 hex>","name":"…","fw":"0.1.0","pad":{…}\|null,"q":<n>}` | First message. `pad` is the chosen treadmill (below), `q` the readings waiting. |
| Tread | `{"t":"welcome","now":<unix ms>}` | Tread's clock, which the bridge takes when it has none. |
| bridge | `{"t":"pad","pad":{…}\|null,"q":<n>}` | The treadmill changed (linked, unlinked, another chosen); also every 5 s. |
| Tread | `{"t":"open"}` / `{"t":"close"}` | Tread records from this bridge from now on / no longer. Readings are sent only in between. |
| bridge | `{"t":"r","s":<seq>,"d":[[atMs,state,speedCenti,elapsedS,distanceM,energyDeci,steps,countdown],…]}` | Readings in order, the first with sequence number `s`. |
| Tread | `{"t":"ack","s":<seq>}` | Every reading below `s` is recorded: the bridge may forget them. |
| Tread | `{"t":"cmd","id":<n>,"op":"start"\|"pause"\|"end"\|"speed","kmh":<x>}` | A belt command. |
| bridge | `{"t":"res","id":<n>,"ok":<bool>,"kmh":<x>,"err":"…"}` | Its result: the speed asked of the pad, or why it was not taken, in words for the user. |

`pad` is `{"addr","name","proto":"urevo","linked","known","model","fw","maker","serial","units","minKmh","maxKmh",
"stepKmh","steps","energy"}`. A reading's `state` is 0 unknown, 1 idle, 2 starting, 3 running, 4 stopping, 5 paused;
speed is in hundredths of a km/h, distance in metres, energy in tenths of a kcal, whatever units the pad itself
counts in; `countdown` is −1 when there is none. The counters are the pad's own session totals, as in
[`docs/writing-a-driver.md`](../docs/writing-a-driver.md).

The bridge only ever sends readings and answers commands; nothing can be asked of Tread through the link. On the
network port Tread answers this route and the ingest routes, nothing else.

## Building

Needs [PlatformIO](https://platformio.org) (`uv tool install platformio`, or `pipx`, or the VS Code extension). The
first build downloads the ESP32 toolchain.

```sh
cd bridge/firmware
pio run                                  # build
pio run -t upload                        # flash over USB (the AtomS3 Lite shows as /dev/cu.usbmodem…)
pio device monitor                       # its log; type {"op":"status"} and Enter
```

If the upload cannot reach the chip, hold the AtomS3's reset button for two seconds until its light turns green
(download mode), then upload again.

| File | What |
|---|---|
| `src/urevo.cpp` | The pad's protocol: frames, checksums, counters. No I/O. |
| `src/pad.cpp` | Bluetooth (NimBLE): scan, link, handshake, liveness, belt commands. Its own task. |
| `src/spool.cpp` | The readings waiting for Tread, in memory and in flash. |
| `src/uplink.cpp` | The WebSocket to Tread. Its own task. |
| `src/main.cpp` | Wi-Fi, the page's HTTP routes, the serial console, the light and the button. |
| `src/dashboard.h` | The page. |

## Testing

Tread's side is tested against a fake bridge over a real WebSocket: `tests/Tread.App.Tests/BridgeTests.cs`.

The firmware has no tests of its own yet. A build with `PLATFORMIO_BUILD_FLAGS=-DBRIDGE_SIMULATE` adds two serial
commands for trying the offline path without walking: `{"op":"simulate","n":150}` lets go of the pad and puts a
made-up walk of 150 seconds, ending now, in the spool; `{"op":"release"}` takes the pad up again. Point such a build
only at a Tread started with a data folder of its own (`--data-dir`): the walk is recorded like a real one.
