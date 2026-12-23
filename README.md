# Tread

[![Build](https://github.com/stefankommm/tread-app/actions/workflows/build.yml/badge.svg)](https://github.com/stefankommm/tread-app/actions/workflows/build.yml)
[![Release](https://img.shields.io/github/v/release/stefankommm/tread-app)](https://github.com/stefankommm/tread-app/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
![macOS 14+, Apple silicon](https://img.shields.io/badge/macOS-14%2B%20Apple%20silicon-black)

**A free, open-source Mac app for walking pads.** Your Mac connects straight to the treadmill over Bluetooth: control the
belt from your desk, have every walk recorded, and see your steps add up. No phone app, no account, no cloud.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/today-dark.png">
  <img src="docs/images/today-light.png" alt="Today: the day's steps in a ring towards the goal, and the belt's speed, pause and end controls beside the walk under way">
</picture>

## What it does

- **Controls the belt.** Start, pause, end and set the speed from the window, the keyboard or the menu bar.
- **Records every walk**, minute by minute: steps, distance, time, energy. It works from the treadmill's own counters, so a
  dropped connection loses nothing and counts nothing twice.
- **Lives in the menu bar**, with today's steps, a small progress ring and the belt's controls.
- **Shows the days**: a daily goal, a calendar, and trends with streaks and averages.
- **Adds your phone's steps**, if you like, from Apple Health, without counting a step twice.
  [How to set it up](docs/apple-health.md).
- **Looks after the treadmill**: lifetime distance, a maintenance log and a reminder to lubricate the belt.
- **Takes drivers.** A treadmill it does not know yet can be added [with a small driver](#add-your-treadmill).

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/calendar-dark.png">
  <img src="docs/images/calendar-light.png" alt="The calendar: a month of days with their steps, hours and goal rings">
</picture>

<sub>The pictures show made-up data.</sub>

## What it does not do

- **Run on anything but an Apple silicon Mac** with macOS 14 or later. There is no Windows, Linux, Intel or phone version.
- **Support every treadmill.** It needs Bluetooth and a driver that knows the treadmill; see [Treadmills](#treadmills).
- **Share a treadmill.** A walking pad talks to one app at a time: close its phone app first. Tread uses one treadmill at a
  time.
- **Record while it is closed.** The Mac has to be awake, in range and running Tread. If you were still in the same walk
  when it connects, it catches up from the treadmill's counters. A [Tread Bridge](bridge/README.md), a small Wi-Fi device
  you build and place beside the treadmill, records without the Mac.
- **Write to Apple Health, or sync anywhere.** Your walks stay in a database on your Mac.
- **Coach you.** No training plans, programmes or heart rate zones. It is not a medical device, and its energy figures are
  estimates.
- **Replace the safety key.** Keep the treadmill's own remote or stop button within reach.

## Treadmills

| Treadmill | Driver | State |
|---|---|---|
| Urevo Spacewalk E3S / CyberPad (URTM028) | `urevo` | **Works.** Used on a real one: connecting, live readings, recording, pause, resume and speed |
| Urevo URTM030, E1L (URTM041) | `urevo` | Written from their known protocol differences, not tried on a real one |
| Any with the standard Bluetooth Fitness Machine Service (FTMS) | `ftms` | Written to the standard, not tried on a real one |

What exactly was seen on hardware, and what was not, is in [docs/how-it-works.md](docs/how-it-works.md#hardware). If you
try one of the untested ones, [tell us how it went](https://github.com/stefankommm/tread-app/issues/new?template=treadmill.yml):
that alone is a useful contribution.

## Install

1. Download **`Tread.dmg`** from the [latest release](https://github.com/stefankommm/tread-app/releases/latest), open it and
   drag Tread onto Applications. Or download **`Tread.pkg`**, an installer that puts it there for you.
2. Tread is not notarised by Apple (that takes a paid developer account), so macOS blocks what you downloaded the first
   time. Try to open it once, then go to **System Settings › Privacy & Security**, scroll down to Security and choose
   **Open Anyway**. With the disk image you can also clear the download mark in Terminal instead:

   ```sh
   xattr -dr com.apple.quarantine /Applications/Tread.app
   ```

3. Open Tread and allow Bluetooth. macOS asks again after every update, because each build is signed anew.
4. Switch the treadmill on, close its phone app, and press **Connect**.

To look around without a treadmill, start the demo; it has a virtual pad, made-up history and data of its own:

```sh
/Applications/Tread.app/Contents/MacOS/Tread --demo
```

If you would rather not trust a download, [build it yourself](docs/development.md): it takes two commands and no Xcode.

## Your data

Everything is in `~/Library/Application Support/Tread`, readable by you alone. Tread sends nothing to anyone. Its page comes
from a small web server inside the app that answers only on your own Mac, and only with a token. One more port opens if you
turn on receiving steps from your phone; it accepts only those, and the readings of a Tread Bridge. More in
[docs/how-it-works.md](docs/how-it-works.md#where-the-data-lives) and [SECURITY.md](SECURITY.md).

To uninstall, quit Tread and delete the app and that folder.

## Add your treadmill

A **driver** teaches Tread one kind of treadmill: which Bluetooth devices are its own, how to read them, and how to command
the belt. Scanning, reconnecting, recording and the whole interface come from the app, so a simple driver is about 90 lines
of C#.

1. Read [docs/writing-a-driver.md](docs/writing-a-driver.md). It covers capturing your treadmill's protocol, the contract
   and testing without hardware.
2. Copy the [sample driver](samples/Tread.Drivers.Sample) and make it speak your treadmill's protocol.
3. Try it: drop the built `.dll` into `~/Library/Application Support/Tread/drivers` and restart Tread. The app itself needs
   no change.
4. [Send it in](docs/writing-a-driver.md#sending-your-driver-in) as a pull request, and it ships with the app.

Not a programmer? [Open a treadmill request](https://github.com/stefankommm/tread-app/issues/new?template=treadmill.yml)
with what your treadmill sends; somebody can build on that.

A driver you install is a program that runs with Tread's permissions. Install only those you trust.

## Contributing

Bug reports, drivers and pull requests are welcome: [CONTRIBUTING.md](CONTRIBUTING.md). How to run, test and release the
app is in [docs/development.md](docs/development.md).

## License

[MIT](LICENSE). The libraries inside the app have licenses of their own: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Tread is an independent project. It is not made, approved or supported by Urevo or any other treadmill maker; their names
are used only to say what it works with.
