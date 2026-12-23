# Developing Tread

The app is a .NET 10 program with its own small web server on 127.0.0.1, and a native window (Photino) showing a React
page. How it records, merges and stores is in [how-it-works.md](how-it-works.md); the page has
[a README of its own](../web/README.md).

| Folder | What is in it |
|---|---|
| `src/Tread.Core` | The contract between the app and a driver: Bluetooth, readings, commands. It depends on nothing else |
| `src/Tread.Drivers.*` | The built-in drivers |
| `src/Tread.Mac` | macOS: CoreBluetooth, the menu bar item, the window's native side |
| `src/Tread.Activity` | The rules: turning readings into walks and minutes, merging sources, statistics |
| `src/Tread.Data` | The SQLite database and its migrations |
| `src/Tread.Health` | Reading Apple Health exports and what phones send |
| `src/Tread.App` | The app: the server, the API, and what ties the others together |
| `web` | The page |
| `bridge` | The Tread Bridge's firmware (PlatformIO) and [its README](../bridge/README.md) |
| `samples`, `tests`, `tools` | A driver to copy, the tests, and checks run by hand |

## Run it

Needs a Mac with Apple Silicon, the .NET 10 SDK, Node 22 and pnpm. Nothing else (no Xcode).

```sh
cd web && pnpm install && pnpm build && cd ..     # the page, built into src/Tread.App/wwwroot
dotnet run --project src/Tread.App                 # the app: window, menu bar item, real Bluetooth
```

### Demo mode

```sh
dotnet run --project src/Tread.App -- --demo
```

A separate data folder (`~/Library/Application Support/Tread-Demo`) filled once with 120 days of made-up walks and
phone steps, the virtual pad connected, on port 5745. The first start takes about 15 seconds to make the history.
Your real data is never touched. Start the belt and the virtual pad walks: countdown, speed ramps, steps.

### Developing

The backend without a window, and the page from Vite with hot reload:

```sh
dotnet run --project src/Tread.App -- --no-window --demo --access-token dev --Tread:Listen=http://127.0.0.1:5740
cd web && pnpm dev                                 # http://127.0.0.1:5741/#access=dev
```

Vite sends `/api` on to 127.0.0.1:5740. `--access-token` keeps the token the same across restarts, so the open
page keeps working; it must be at least 16 characters, except with `--demo`. For your real data, drop `--demo` and
choose a longer token.

Without a backend at all, the page answers itself in the browser:

```sh
cd web && pnpm dev:mock                            # http://127.0.0.1:5741/?mock=running#/
```

with scenarios such as `running`, `paused`, `disconnected`, `bluetooth-off`, `goal-met`, `empty` (all in
[web/README.md](../web/README.md)).

Other flags: `--start-hidden` (only the menu bar item, as at login), `--data-dir <folder>` (or `TREAD_DATA_DIR`),
`--lan-ingest on|off` (let a phone on the same network send steps, and a Tread Bridge its readings; takes
effect at the next start),
`--Tread:Simulator=true` (offer the virtual pad without the demo history), `--Tread:Bluetooth=false`, `--no-sound`
(for tests, below).

### Tests and checks

```sh
dotnet build Tread.slnx                            # zero warnings: warnings are errors
dotnet test Tread.slnx
cd web && pnpm lint && pnpm typecheck && pnpm test
node tools/contract-check/check.mjs                # against a running demo: every route vs web/src/lib/api-types.ts
```

The contract check reads the TypeScript shapes with the TypeScript compiler, checks every route's JSON against
them, then walks the simulator through the API and checks that the steps of the state, the day, its hours, the
session, its minutes and the stats agree exactly. It changes the demo's data. Run the demo for it with a data folder
and a Trot folder of its own (`--data-dir /tmp/tread-check --Tread:TrotFolder=/tmp/no-trot --Tread:Bluetooth=false`),
so that neither your walks nor your Trot history are read.

#### Testing without a sound: `--no-sound`

```sh
dotnet run --project src/Tread.App -- --demo --no-sound --data-dir /tmp/tread-quiet --Tread:Bluetooth=false
```

For tests only. Every page the app serves (the window's and the menu bar view's) gets a script at the very top of
its `<head>` that sends whatever reaches an AudioContext's output through a gain of zero and makes `play()` of an
audio or video element mute it: the page runs its sounds as usual and nothing reaches the speakers. It is the
script `web/scripts/ui-audit.mjs` puts in its pages, except that an OfflineAudioContext (which renders into a buffer,
not to the speakers) is left as it is. Only the response changes, not the files in `wwwroot`; the
Content-Security-Policy is the same in both modes (it restricts no scripts). The window and the popover open their
pages with `&silent=1` then, so WebKit never shows a copy of the page it kept from a normal start. Any start of the
windowed app by a test or a script uses it.

With `--no-sound`, `TREAD_SELF_CHECK=<file>` makes the app check its shell once the pages are loaded, write the
result to the file as JSON and quit (`TREAD_SELF_CHECK_POPOVER=1` also opens the menu bar view for two seconds):
whether the key-beep guard is on each window, and in each page whether it is muted, what it was told about the
microphone and whether audio may start without a click (an AudioContext made from a script that is not a user
gesture: `running` means it may), and in each page whether the link guard is in place and keeps the page where it is
(a script navigation away, a clicked web link, one in a new window and a mailto: link are tried, with a recorder in place
of the browser, so nothing opens). Add `--start-hidden` to keep the main window off the screen.

## Build the app

```sh
./publish.sh          # dist/Tread.app and dist/Tread-mac.zip
./publish.sh dmg      # those, and dist/Tread.dmg and dist/Tread.pkg (also needs python3)
tools/smoke-test.sh   # starts dist/Tread.app without a window on made-up data and checks that it answers
```

`Tread.app` is self-contained: one program file, ad-hoc signed. Copy it to Applications and open it; a copy you built
yourself opens without the warning a downloaded one gets. macOS asks once for Bluetooth; since the permission belongs to
the signature, it asks again after each new build. The icon is `assets/AppIcon.svg`; `assets/make-icon.sh` turns it into
the `.icns`. `assets/dmg-settings.py` lays out the disk image.

## Continuous integration and releases

`.github/workflows/build.yml` runs on every push to `main` and every pull request: the page's lint and tests, all the .NET
tests, then the disk image and the installer. It starts the app from the disk image, installs the package and starts that
too. Both files are kept with the run, so a pull request can be tried without building it.

To release, set `<Version>` in `Directory.Build.props`, merge that, and push the tag:

```sh
git tag v0.2.0 && git push origin v0.2.0
```

The workflow refuses a tag that does not match the version, and otherwise publishes a release with `Tread.dmg`,
`Tread.pkg` and their SHA-256 sums.
