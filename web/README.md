# Tread web

The page of the Tread app: React 19, Vite 7, Tailwind 4, shadcn on Base UI, TanStack Router and Query. It is built
into `../src/Tread.App/wwwroot`, embedded into the app, and shown in two places:

- the main window, `http://127.0.0.1:<port>/?shell=desktop#access=<token>`
- the menu bar popover, `http://127.0.0.1:<port>/?view=mini#access=<token>`

The API contract is `src/lib/api-types.ts` (frozen: routes in its header, every shape below them).

## Run

```sh
pnpm install
pnpm dev:mock      # no backend: the API is answered in the browser (src/mock), http://127.0.0.1:5741
pnpm dev           # against the app on 127.0.0.1:5740 (/api is proxied)
pnpm build         # vite build into ../src/Tread.App/wwwroot, then typecheck
pnpm lint
pnpm typecheck
pnpm test          # node:test over tests/ (the sound policy, state cues and keyboard rule)
pnpm sound:check   # renders every sound offline, measures it and checks the sound spec's criteria
```

### Layout audit (WebKit)

The app runs in WKWebView, Safari's engine, on a Mac whose scroll bars may take room (a mouse plugged in). Chromium
screenshots hide most layout bugs of that setup, so the audit drives Playwright's WebKit against the mock:

```sh
VITE_MOCK=1 pnpm exec vite --port 5881 --strictPort --host 127.0.0.1 &   # any free port
node scripts/ui-audit.mjs http://127.0.0.1:5881                         # everything, ~6 min with 4 workers
node scripts/ui-audit.mjs http://127.0.0.1:5881 --quick --only calendar  # 4 scenarios, flows whose name has "calendar"
```

It loads every view at 1180×780 and 940×640 and the menu bar page at 360×440, light and dark, in every mock scenario,
then plays the flows in `FLOWS` (the belt from start to end, connecting, the Trot notices, the day panel's walk, its
chart tooltips, Delete and Add steps, the month's day tip, the week, Trends' tooltips and ranges, renaming and
forgetting a pad, scanning, the pad's switches, the Apple Health drop zone through sending, done and failed, the Trot
import, network receiving, the sound check, the menu bar page's Start and Pause, the Care card in every lubrication and warranty state with the odometer, a log
entry and the purchase date edited, "I lubricated it" and a removal, the reminders on Today shown and dismissed, the
break advice passing, the menu bar's reminder mark, and the break advice setting; the treadmill's profile with and
without a photo, a generic and a motorised treadmill, the profile sheet open and typed in, a photo refused (wrong type,
too big), sending, sent and removed, a photo that cannot be drawn, a saved treadmill's details unfolded, the connected card's
"About this treadmill", its "…" menu with Forget, Connect by itself, the lubrication interval changed, refused and set back,
the speed controls dimmed while paused and slowing down (their tip, ↑ / ↓ refused, a refused speed in a race), the incline switched on and off on Devices
and on Today while walking, its tips, the menu bar's incline mark and a past walk on the incline; every new request refused with `&fail=` (the incline, a photo sent, removed and loaded, the profile loaded and saved, the Care card loaded and saved, the settings); a 6-digit odometer in km, in miles and on a German Mac; a product name, a specification, a treadmill name and a log note with no space to wrap at), and the edges in `EDGE` (5- and
6-digit counts, goals of 500 and 50,000, miles with Sunday weeks, a German Mac, keys pressed faster than the belt
answers, the window resized with a panel open, a pad name and a note with no space to wrap at). After every step it
fails on:

- an element sticking out of its parent's content box (negative margins and screen-reader text excepted),
- a box that scrolls or clips sideways, and text cut without an ellipsis,
- layout shift: anything whose x or width changed in a step that only opened, grew or changed state,
- a keyboard focus ring cut by an overflow ancestor (every visible control is focused in turn),
- page and console errors,
- on the German Mac, any number or date that is not written the English way ("12.500", "3,2", "Okt"),
- on Devices, two visible controls with the same accessible name.

It runs twice: `overlay` (WebKit's own overlay scroll bars) and `classic`, which gives every scroller a 15px bar that
is always there and takes room, as macOS draws it with a mouse; the classic pass adds 1180×1180 pages that start out
not scrolling and then grow (`GROWING`). Screenshots of every state, and `report.json`, go to `--out` (default
`tread-ui-audit` in the system's temporary folder); the exit code is 1 when anything was found. Every page's audio goes through a gain
of zero: nothing reaches the speakers (the same script as the app's `--no-sound`, `src/Tread.App/PageSilence.cs`, which
leaves an OfflineAudioContext alone; a test in Tread.App.Tests keeps the two the same). Options: `--pass overlay|classic`, `--quick`, `--only <text>` (matches flow,
pass, theme and size), `--workers <n>`, `--out <dir>`. A new interactive state goes into `FLOWS` with its `kind`
(`expand`, `state`, `overlay` or `navigate`) and, when a step changes a width on purpose, an `allow` list.

Against the real app in a browser, open it once through the app's own link (it carries `#access=`); the token is
then kept for that tab.

## Mock scenarios

Add `?mock=<name>` to the address (before the `#`): `http://127.0.0.1:5741/?mock=running#/`.

| name | what it shows |
|---|---|
| `idle` (default) | connected, belt still, about two thirds of the goal |
| `running` | a 24-minute walk at 3.2 km/h under way |
| `paused` | a walk on hold |
| `disconnected` | nothing connected; Connect scans, connects and works |
| `connect-fails` | Connect scans, then gives up with a problem |
| `reconnecting` | the link dropped, the app is trying again |
| `goal-met` | 12,840 steps: the second lap and "Goal reached" |
| `empty` | first run: no history, no devices, no imports |
| `bluetooth-off` | Bluetooth switched off |
| `unauthorized` | macOS has not allowed Tread to use Bluetooth |
| `unreachable` | answers for 2.5 s, then the app "dies" (stale data greyed, notice after 8 s) |
| `noaccess` | every request is refused with 401 |
| `stale` | a walk under way; after 3 s the pad stops answering while the link stays up (numbers dim) |
| `no-switches` | connected to a pad that does not answer about its beep and auto-pause switches (as the URTM028) |
| `no-energy` | a walk on a pad that reports no energy |

Trot, the other walking pad app, is added with `&trot=<name>` and any scenario: `running` (on this Mac, running and
holding the pad: Connect fails), `found` (on this Mac, not running), `imported` (its walks already imported); both
`running` and `found` offer 10 walks on one day a week ago, 4,860 steps. `&ingest` shows receiving steps from the
network as switched on. `&steps=123456` sets today's total, and `&goal=500`, `&units=imperial` and `&week=sunday` start
with those settings.

Care (the odometer, the maintenance log, the lubrication and warranty reminders, the break advice; `src/mock/maintenance.ts`)
is set with these, with any scenario:

| option | what it shows |
|---|---|
| `&care=ok` (default) | last lubricated 34 days ago, a cleaning and a first lubrication in the log, 64 km and 19.5 h entered for before Tread |
| `&care=soon` | 186 of 200 km since the last one: "Due soon" on the Care card only, no reminder on Today |
| `&care=due` | 3 months and 2 days since the last one (due by time, 150 km): the reminder line on Today and the mark in the menu bar |
| `&care=overdue` | 236 of 200 km: overdue by distance |
| `&care=never` | no lubrication in the log: counted from the first use, overdue |
| `&care=new` | a treadmill with no care data at all: no walks, nothing entered, nothing logged, no purchase date (add `&profile=generic` for a driver with no lubrication advice either) |
| `&warranty=running` (default) | bought 10 months ago, 24 months |
| `&warranty=soon` | bought 23 months ago: in the warranty's last 3 months, a reminder on Today |
| `&warranty=ended` | bought 25 months ago |
| `&warranty=none` | no purchase date |
| `&beltrun=62` | the belt has run 62 minutes without a 10-minute break (with `mock=running` the advice shows at once; `beltrun=59.95` passes it a few seconds after loading) |
| `&advisory=30` | Settings' break advice at 30 minutes (`0` is off) |
| `&odometer=123456` | that many km (and belt hours at 4 km/h) entered for before Tread: long numbers on the Care card |

The reminder dismissals are kept per Mac in `localStorage` (`tread-reminders-dismissed`); clear it to see them again.
The belt run grows while the mock belt moves and ends after a 10-minute pause, as the backend's.

The treadmill's profile, photo and manual incline (`src/mock/profile.ts`, resolved as the backend does: the user's value,
then the driver's, then the device's) are set with `&profile=<name>`, with any scenario:

| option | what it shows |
|---|---|
| `&profile=e3s` (default) | a URTM028 as the Urevo driver describes it (UREVO Spacewalk E3S: 6 km/h, 100 × 40 cm, a manual 3 % incline, nine specifications), a product link, and a sample photo drawn on a canvas by the mock. About one past walk in three of the last 60 days was at 3 %, one in seven partly: their energy is Tread's, the treadmill's own beside it |
| `&profile=no-photo` | the same, without a photo (the stage shows the line drawing and "Add a photo") |
| `&profile=incline-on` | the same with the incline switched on: with `mock=running` the walk under way is recorded at 3 % and Tread's energy is above the treadmill's |
| `&profile=generic` | a generic FTMS treadmill no driver knows: no maker, no model, no specifications, no photo, no incline |
| `&profile=motorised` | a treadmill with a motorised incline up to 12 %: no switch, the treadmill sets it |
| `&profile=two` | the pad, plus a second saved treadmill (a generic one) that is not connected |
| `&profile=broken-photo` | the pad with a photo WebKit cannot draw (a JPEG's first bytes, then nothing): the drawing and "This photo cannot be shown here" with Replace |

`mock=disconnected` shows the pad saved but not connected, its profile under its row's Details. A photo is refused as the
backend refuses it: over 10 MB (413, "The photo is too big: at most 10 MB."), empty, or not a JPEG, PNG, WebP or HEIC by
its first bytes (400). Saving the profile checks the contract's limits with the backend's words; `PUT …/incline`
answers 409 for a treadmill without a manual incline of a known height. `PUT /treadmill/speed` answers 409, with the
backend's words, unless the belt counts down or runs (idle, paused, slowing down, no reading yet), as the app does: the
page dims every speed control in those states ("Start the belt to change the speed" on hover), and still copes when a
409 arrives in a race (the readout goes back, one message).

Any request group can be made to fail with `&fail=<group>[,<group>…]` (a 500 with "Tread could not do that just now.
Try again in a moment."), with any scenario, to see each failure path:

| group | what fails |
|---|---|
| `incline` | `PUT …/incline`: the switch goes back and a toast says why |
| `profile-load` | `GET …/profile`: the specifications and the edit sheet say it could not be loaded |
| `profile` | `PUT …/profile`: the sheet (and the Care card's purchase date) keep what was typed and show the message |
| `photo-load` | `GET …/photo`: the stage shows the line drawing |
| `photo` | `PUT` and `DELETE …/photo`: the message shows over the photo |
| `care-load` | `GET …/maintenance`: the Care card offers Try again |
| `care` | the odometer and every log write: the form stays open, a toast says why |
| `settings` | `PUT /settings`: the setting goes back, a toast says why |

Combine with the page kinds: `/?view=mini&mock=running`, `/?shell=desktop&mock=paused`. The mock has 120 days of
history (phone through the day, treadmill walks on workdays, a week away, manual entries, a streak), a simulated
belt (3-2-1 countdown, speed ramps, slow-down on pause, 1 Hz counters) and the event stream as a real
`text/event-stream`. From the console: `treadMock.world.remoteSpeed(4)` plays the handset remote,
`treadMock.world.addFinishedWalk(30, 3)` adds a walk, `treadMock.world.stepOff()` leaves the belt running with nobody on it
(belt time, distance and energy but no steps; `stepOff(false)` steps back on), `treadMock.world.setSilent(true)` makes
the pad stop answering.

The mock is loaded by a dynamic import behind `VITE_MOCK=1` (`.env.mock`), so `pnpm build` leaves it out.

## Structure

```
src/
  main.tsx                 takes the token, installs the mock or the desktop shell, renders App or MiniApp
  app/                     the main window: providers, router (hash history), shell, sidebar, status notice
  views/
    today/                 Today (ring, control card, timeline)
    mini/                  the menu bar popover
    calendar/ trends/ devices/ settings/   one folder per view, each exporting <Name>View from index.tsx
  components/
    ui/                    primitives copied from VybookujTo (and shadcn slider/progress)
    walk/                  the shared walking components (below)
    page-frame.tsx         PageFrame, PageHeader, PageToolbar
  hooks/                   use-now, use-hotkeys, use-settings, use-belt, use-element-width, …
  lib/
    api.ts                 token handling, request(), ApiError/NoAccess, `api.*` for every route
    api-types.ts           the contract (frozen)
    live-state.ts          useAppState(): the one live AppState (event stream, polling, unreachable)
    query-keys.ts          `qk.*` TanStack Query keys
    format.ts              steps, distance, speed, pace, energy, durations, dates; metric or imperial
    dates.ts               "YYYY-MM-DD" day keys, always local
    desktop.ts             drag regions, full screen, popover visibility, sendNative()
    hotkeys.ts             the single-key shortcut guard and the shortcut lists
    sound/                 the sounds: recipes as data (palette.json), the Web Audio engine, when each plays
                           (cues.ts for what the user does, state-machine.ts for what the treadmill and the day do,
                           main window only), wake.ts (when the AudioContext is made: at load in the app's window
                           and menu bar view, at the first click in a browser, never with sounds Off; nothing
                           sounds before the page settled), and quiet-keys.ts, which stops the macOS alert beep
  mock/                    the in-browser API (dev only)
```

## Add or fill a view

1. Work inside `src/views/<name>/`. `index.tsx` exports `<Name>View`, which the router already uses.
2. Wrap it in `<PageFrame header={<PageHeader title="…" />}>`. `scroll={false}` when the body scrolls by itself.
3. History comes from TanStack Query with the keys in `lib/query-keys.ts` and the functions in `lib/api.ts`:
   `useQuery({ queryKey: qk.days(from, to), queryFn: () => api.days(from, to) })`. After a change, invalidate
   `qk.history` (all history) or the narrower key. A walk ending invalidates `qk.history` by itself (app/live-sync).
4. Live things (the connection, today's totals) come from `useAppState()`; never poll `/api/state` yourself.
5. Today's date: `useTodayKey()`; the time: `useNow()` (never `new Date()` in render, see hooks/use-now.ts).
6. Units: `const units = useUnits()` and the `lib/format.ts` functions. Never `toLocaleString()`: the format is fixed
   to English.
7. Page keys: `useHotkeys((e) => …)` (ignores typing, modifiers and open overlays). 1–5 are taken by the shell.
8. Calendar search parameters (`month`, `day`, `view`) are validated in `app/search.ts`; read them with
   `useSearch({ from: "/calendar" })` and change them with `useNavigate()({ to: "/calendar", search, replace: true })`.

A brand new view also needs a line in `app/router.tsx` and in `app/nav.ts`.

## Desktop shell

With `?shell=desktop`, `<html>` gets `desktop-shell`: the sidebar's top strip leaves 52px for the traffic lights,
text selection is off on chrome (`select-text` turns it back on), and the cursor is the default one. The sidebar's
top strip and every `PageHeader` carry `data-drag-region`: a primary press there (not on a button, link, field,
`[role=button]` or `[data-no-drag]`) moves the window and a double-click zooms it. The page sends the rectangles
up front, `tread:window:regions {"drag":[[x,y,w,h],…],"noDrag":[…]}` in CSS pixels from the window's top left
(lib/desktop.ts), on load, on resize, on a route change and whenever the layout moves; the native side then takes
those presses itself with no round trip. While a dialog or sheet is open nothing drags, and popups over a header
are no-drag. A press the native side did not take still reaches the page, which falls back to sending `window:drag`
(and `window:zoom` on a double-click). The native side sends `tread:fullscreen` `{ on }` (toggles `.fullscreen`) and, to the popover,
`tread:popover` `{ visible }` (live updates pause while hidden).
