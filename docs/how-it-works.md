# How Tread works

What the app keeps and where, how it counts, and what has been seen on real hardware.

## Where the data lives

`~/Library/Application Support/Tread/` (`Tread-Demo` for the demo):

- `tread.db` - SQLite: walks, minute by minute, phone samples, manual entries, devices and their profiles, the
  maintenance log, settings.
- `tread.log` - what the app did, and why a start failed. Readable by you alone, like the folder.
- `access-token.txt` - the token the page must send with every request (below). New at every start.
- `drivers/` - driver `.dll` files of your own.
- `devices/<id>/photo.<jpg|png|webp|heic>` - each treadmill's photo, as it was uploaded (never re-encoded).
- `imports/` - files to bring in: a copy of Trot's database, and for a treadmill model `<model>-photo.<ext>` and
  `<model>-profile.json` (say `urtm028-photo.webp`), which a saved device of that model takes once (copied, the files
  stay) when it has no photo yet: the photo, and the profile values its driver does not already know.

- `backups/before-upgrade-<date-time>.db` - a copy of `tread.db` made just before a new version upgraded it (the
  last 5 are kept; files of your own in that folder are left alone). To go back, quit Tread and copy one over
  `tread.db` (with the older version of the app).

To check that a new version upgrades a database without losing anything, on a copy of it:

```sh
tools/upgrade-check/run.sh "$HOME/Library/Application Support/Tread/tread.db" --into /tmp/tread-upgrade
```

It copies the file (nothing opens the original, whose SHA-256 it checks before and after), upgrades the copy the way
the app does at start, and prints every walk and day before and after; exit code 0 when they are all the same.

The local server answers only on 127.0.0.1 and only requests carrying the access token in the `X-Tread-Access`
header; the window and the menu bar view get it in their address, after the `#`. Requests from other web pages
are refused. In a browser, open `http://127.0.0.1:5740/#access=<contents of access-token.txt>`.

## Today for scripts

One route answers without the access token, for scripts, widgets and Shortcuts on this Mac: today's totals, read
only (`GET`, or `HEAD` to see whether Tread runs). It is answered on 127.0.0.1 only (never on the network port for
phones), and only to a request addressed to `127.0.0.1` or `localhost`. 127.0.0.1 is shared by everything on the
Mac: any program, and anyone else logged in to it, can read today's steps and whether the belt is moving.

```sh
curl -s http://127.0.0.1:5740/api/v1/today
# {"date":"2026-11-25","timezone":"Europe/Prague","steps":8412,"goal":10000,"goalMet":false,"walkingSeconds":3020,
#  "activeSeconds":3175,"distanceKm":3.9,"energyKcal":210,"sessions":2,"asOf":"2026-11-25T14:03:11+01:00",
#  "live":{"connected":true,"state":"running","speedKmh":3.5,"lastReadingAt":"2026-11-25T14:03:10+01:00","stale":false}}
curl -s 'http://127.0.0.1:5740/api/v1/today?format=text'
# 8412
```

`steps` is the day's merged total (treadmill, phone, typed in), as the page shows it. `activeSeconds` is the time the
belt moved, `walkingSeconds` the part of it with someone walking on the belt. `live.stale` is true while a connected
treadmill has sent nothing for a few seconds. With `--demo` the port is 5745.

## Recording and merging

While a treadmill is connected, the driver turns its notifications into readings about once a second: belt state,
speed, and the device's own running totals of distance, energy, steps and time. The recorder turns the growth of
those totals into minutes: each minute of a walk stores the steps, distance, energy and seconds with the belt
moving. A counter that goes back (the pad restarted its session, or went to standby) starts a new base instead of
being subtracted, and readings that come back after a gap are caught up from the totals, so nothing is counted
twice and a reconnect loses nothing. Whether counters seen after the app was away still belong to the walk it
left is judged against how long the pad keeps a paused walk: 10 minutes on the Urevo pads (their manual), so after
more than that (with two minutes of slack for the clocks) the counters are a new walk; 30 minutes for a pad whose
driver does not say. A walk that ended and a new one that counted past it within that time cannot be told apart by
the counters, and the old walk's steps are then taken off the new one. A pad that only reports distance gets steps worked out from the stride length
in Settings. A walk ends when the pad ends its own session (End walk in Tread, or the remote); one with no steps
and under 10 seconds on the belt was a tap on the remote and is not kept.

A day's total puts all sources together minute by minute. The iPhone and the Watch count the same steps, so the
larger of them is taken. Then, in the default "smart" mode, the source that counted the most in that minute wins:
one person cannot take treadmill steps and phone steps at the same time, so a phone in the pocket on the pad is not
added on top. "Sum" adds the sources instead, for a phone left on the desk that never counts the pad. Steps typed in
by hand are added on top. The same phone brought in by two ways (the export and Health Auto Export) is the same
steps twice, so the larger is taken there too. Each minute is put on the local clock only after that, with the
treadmill's offset when it walked then, so a phone export written in another time zone still meets the walk it
counted. The hour bars, the calendar, the trends and the menu bar all use the same totals. Walks imported from Trot
that Tread recorded itself (both on the same pad session, told by the pad's own counters) are not counted twice. An
imported Trot walk says "On Trot"; it adds no treadmill to Devices, and Settings > Trot can take the whole import out
again (and bring it back).

## The treadmill's profile, incline and care

Each saved treadmill has a profile: the product name, a link, the purchase date, a photo, its specifications (label
and value lines, in any language, to edit, add and remove) and the facts the app uses: the highest incline, how the
incline is changed (none, manual, motorised) and the lubrication interval. Each value comes from the best source
that gives it: what the user saved, then what the driver knows about the model from its papers (the Urevo driver
knows the URTM028, the Spacewalk E3S: 6 km/h, 3 % by fold-out feet, a 100 × 40 cm belt, lubricate every 200 km),
then what the treadmill itself reported.

**Manual incline.** The E3S's incline is a pair of fold-out feet, which the pad cannot sense (it reports an incline
range of 0 to 0). So the user tells Tread: "incline on" per treadmill, at the profile's height, switched at any time,
also mid-walk, and remembered across restarts. Every walk stores the incline that applied, minute by minute, with its
average over the belt time and whether it changed during the walk.

**Energy.** A walking pad's kcal figure comes from speed and time only: it knows neither the incline nor the walker's
weight. While the incline is on, Tread multiplies each reading's energy by the ratio of the ACSM walking equation
uphill to the flat:

    (3.5 + 0.1 v + 1.8 v g) / (3.5 + 0.1 v)      v = speed in metres per minute, g = grade as a fraction

1 on the flat, about 1.32 at 3 km/h and 3 %, 1.4 at 6 km/h and 3 %. It needs no body weight: the weight is in both
halves and cancels out. Its limits: it is a population average, made for walking at roughly 3 to 6 km/h, and it
assumes the walker does not hold on (holding the handles takes much of the climb off the legs, and the figure is
then too high). Tread keeps the pad's own figure beside its own: the energy everywhere (walks, minutes, days, trends)
is Tread's, and walks and minutes also carry the pad's. Walks recorded before this have both the same.

**Odometer and maintenance.** Per treadmill: lifetime belt hours, walking hours and km (what Tread recorded, plus an
amount entered once for the time before Tread), and a maintenance log (lubrication, belt adjustment, cleaning, notes,
each with the day and the odometer then; back-dating works). The lubrication reminder counts from the last
lubrication (or from the first use, flagged as never logged) and is due at the profile's interval (200 km when
nobody says) or after 3 months, whichever comes first: "soon" in the last tenth before that, "overdue" a tenth past.
With a purchase date, the warranty (24 months unless saved otherwise) shows a reminder over its last 3 months. And
after 60 minutes of continuous belt time (Settings; pauses under 10 minutes do not break it, 0 turns it off) the
state says a break is advised. All of it is information only: Tread never stops the belt.

## Tread Bridge

The treadmill can also be reached through a [Tread Bridge](../bridge/README.md): an ESP32 (M5Stack AtomS3 Lite) beside
it that keeps the Bluetooth link and sends the readings to Tread over Wi-Fi. It keeps them in its flash while Tread
cannot be reached, so a walk is recorded also when the Mac was off, and stored at the time it was walked. It connects
to the same network port as the phone's steps (`--lan-ingest on`, port 5742), with the same token, and its treadmill
shows in the Devices page under the driver "Tread Bridge".

## Hardware

Seen on the real Urevo URTM028 (Spacewalk E3S, firmware V90.08.15), over more than an hour of use:

- Scanning finds it (it advertises the FTMS service, 0x1826, and is matched by the `urevo` driver), and connecting
  to it from the app; its device information and units are read.
- Live readings about once a second: speed, belt time, distance and steps. The pad counts real footfalls: a running
  belt with nobody on it adds no steps, while its time, distance and energy keep growing.
- A walk already under way when the app connected is credited from the pad's own counters.
- After the app restarted, it reconnected by itself and went on with the same walk without counting a step twice.
- Pause (`53 0A`), resume from pause (`53 09`; `53 01` does nothing on this pad once paused), and setting the speed.
- Its features reply (`02 50 03 09 03` answered `02 50 03 00 00 02 0F 03`): no incline, can auto-pause, cannot mute.

Not seen on the real pad yet (all of it works against the simulator and against recorded protocol traces in the
driver tests):

- Ending a walk from the app (`53 03`), and the pad's end-of-walk summary frame.
- Standby: when the pad sleeps, what the app shows, and reconnecting when it wakes.
- The pad's switches (beep, auto-pause): reading them (`02 40 02 18 03`) got no answer while the belt ran; when
  idle is not known. Bytes 13 to 16 of its status frames are not understood yet (seen as `00 00 00 00`,
  `00 04 00 0E` and `21 00 00 00`); they go to the debug log only.
- The FTMS driver on any real treadmill.

Also not tried by a person: dragging and zooming the window by its header, full screen, launch at login, the
Dock icon at a hidden start, a phone sending steps over the network (and whether the macOS firewall asks), the
pages going quiet during a real call, and pressing keys the page does not take (that no alert sound plays was
checked by reading the app's state, not by ear).

## Known limits

- Apple Silicon only, macOS 14 or later. The Mac interop is arm64 only.
- One treadmill at a time. A walking pad talks to one app at a time: close its phone app, or Tread cannot see it.
- The manual incline is what the user says: walked with the feet down but the switch off, the climb is not counted
  (and the other way round). Its energy is a population estimate (see above).
- The odometer counts what Tread recorded; walks imported from Trot are not in it (enter the use before Tread
  instead), nor is use while Tread was not connected.
- The Bluetooth permission is asked again after every new (ad-hoc signed) build.
- `GET /api/days` carries no hours, so the calendar's month view asks for each day's hours separately.
- Receiving steps from the network is switched in Settings (or with `--lan-ingest on|off`); the port opens or closes
  at the next start.
- The window is dragged by its header through native drag regions the page sends; a press the native side missed
  falls back to a message from the page, which acts only while the button is still down.
- Unhandled key presses make no alert sound in Tread's window and menu bar view (the page takes them, and a native
  net catches what it misses); in any other window of the app (an open panel, say) they beep as usual.
- Quiet in calls: the app asks CoreAudio every 3 seconds whether any program takes sound in from a microphone, and
  tells both pages (`tread:mic`). It never opens the microphone and needs no permission. Any program counts:
  dictation or a recording app quiets the sounds too. Before macOS 14.2 it can only ask whether the default input
  device runs, which on a headset that also plays sound counts music as a call.
- The menu bar view's page exists only once the view was first opened; until then nothing in it can play. Both pages
  make their sound engine at load, without waiting for a click (the shell allows audio without one), so a walk's start,
  the goal and a saved walk are heard after a start in the menu bar; nothing sounds in the first moments of a page.
- Links: a web link (http or https) clicked in the window or the menu bar view opens in your default browser. Nothing
  can take either page away from Tread's own (a link, a script or a redirect to another address is stopped); any other
  kind of link (mailto:, file:) is ignored and logged once.
- Speed: Tread sends a speed only while the belt counts down or runs; paused or slowing down, the speed controls are
  dimmed and say so.
