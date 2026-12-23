# Getting your iPhone and Apple Watch steps into Tread

Tread counts every step you take on the treadmill. The steps you take everywhere else are counted by your iPhone and
Apple Watch and kept in Apple Health. Bring those in as well and Tread shows your whole day.

A Mac cannot read Apple Health. Apple keeps Health data on the iPhone (and the Watch) only, and gives Mac apps no
way to reach it. So the steps have to come from the phone, in one of three ways:

| Way | Cost | Automatic | Detail |
|---|---|---|---|
| [Import the Health export](#1-import-the-health-export) | free | no, you repeat it when you like | every sample, per device |
| [Health Auto Export app](#2-health-auto-export-automatic) | Premium, about $7 a year | yes, whenever the phone is unlocked | minute buckets |
| [A Shortcuts automation](#3-a-shortcuts-automation-automatic) | free | yes, on a trigger you choose | what your Shortcut sends |

Whichever you choose, Tread stores steps, walking and running distance, and active energy. Heart rate, sleep and
everything else stay on your phone.

## 1. Import the Health export

The simplest way, and the right first step: it brings in your whole history.

1. On the iPhone, open **Health**, tap your picture (top right), then **Export All Health Data**, and **Export**.
   This can take a few minutes for years of data.
2. Send the **export.zip** to the Mac: AirDrop is quickest. Save to Files and iCloud Drive also work.
3. In Tread, import it from the Apple Health section, choosing the export.zip. You do not need to unzip it, but an
   unzipped `export.xml` works too.

Good to know:

- **Import again whenever you like.** Every sample has a fixed identity, so a sample that is already in Tread is
  replaced, never added twice. Import a newer export and you get what is new.
- **Large exports are fine.** The file is read as it goes, never held in memory whole: a 600 MB export reads in
  seconds.
- **The import tells you what it found:** samples per device and per kind, the first and last day, and anything it
  could not read, with the reason and where in the file it was. Nothing unreadable is dropped without being counted.
- The export is a snapshot. For steps that keep arriving by themselves, use one of the automatic ways below.

## 2. Health Auto Export (automatic)

Health Auto Export – JSON+CSV (App Store) is an iPhone app
that sends your Health data to an address on a schedule. Tread understands its format as it is.

What you need:

- The app's **Premium** plan: the REST API automation is not in the basic plan.
- **Receiving from the network** turned on in Tread. Tread then shows an **address** and a **token**. Keep the token
  to yourself: it is what lets your phone, and only your phone, send steps.
- The iPhone and the Mac on the same Wi-Fi.

**Only on a network you trust.** The phone talks to Tread in plain HTTP, unencrypted: anyone on the same network
who sees one request can read your steps and the token in it, and with the token send steps of their own (or
remove steps a Shortcut sent, as a replacing batch does). Nothing else is reachable on that port, and a batch
cannot touch the walks, your Health export or what Health Auto Export sent under another name. The port listens on
every network the Mac is on (Wi-Fi, Ethernet, a VPN), so turn receiving on at home, and off before you take the Mac
to an office, a café or a hotel. If you think the token was seen, make a new one in Settings: the old one stops
working at once.

In Health Auto Export, add an automation:

| Setting | Value |
|---|---|
| Automation type | REST API |
| URL | the address Tread shows, ending in `/api/ingest/v1/health-auto-export` |
| Headers | `Authorization` = `Bearer ` followed by the token Tread shows |
| Export format | JSON |
| Data type | Health Metrics |
| Metrics | Step Count, Walking + Running Distance, Active Energy |
| Summarize data | on |
| Time grouping | **Minutes** |
| Date range | Default (yesterday and today) |
| Batch requests | on, if you send a long date range |

Why minutes: Tread lines your phone's steps up with the treadmill's minute by minute (see
[double counting](#double-counting) below). Hourly buckets still work, but within an hour Tread cannot tell treadmill
steps from steps around the house, so the total for that hour is less exact.

Limits that come from iOS, not from Tread:

- Health data cannot be read while the iPhone is locked. A sync that falls while it is locked sends nothing, so syncs
  happen when you use your phone. The app's schedule is a wish, not a promise.
- Sending the same days again does no harm. Every bucket is stored once, known by its start (the app does not say
  how long its buckets are, so without the aggregation header Tread guesses from their spacing, and a guess may
  differ from one sync to the next); a bucket that has grown since the last sync is updated.

If the app sends source names joined with "|" (for example `iPhone|Apple Watch`), it asked Health for the combined
count of both devices, which Health has already cleaned of overlap. Tread notes that and does not try to clean it
again.

## 3. A Shortcuts automation (automatic)

Free, and built into the iPhone, but you build it yourself. Tread accepts a simple text format that Shortcuts can
make without nested dictionaries.

What you need: **receiving from the network** turned on in Tread, its address and token, and the iPhone on the same
Wi-Fi as the Mac.

The Shortcut:

1. **Find Health Samples** where Type is **Steps** and Start Date is **in the last 2 days**. Choose **Group By: Minute**,
   and limit it to one source (Sources: your iPhone, or your Watch) if you wear both, so the two do not overlap.
2. **Repeat with Each** sample, and inside it a **Text** action:
   `Start Date|End Date|Value|Source`. Format both dates with **Format Date**, Date Format **ISO 8601**, with the time
   included, so they carry your time zone, such as `2026-11-25T09:00:00+01:00`.
3. **Combine Text** from the Repeat Results, with **New Lines**.
4. **Get Contents of URL**: the address Tread shows, ending in `/api/ingest/v1/samples`, Method **POST**, header
   `Authorization` = `Bearer ` and the token, Request Body **JSON** with these fields:

| Field | Value |
|---|---|
| `schema` | the number `1` |
| `provider` | `shortcuts` |
| `device` | `iPhone` (used for lines without a source) |
| `granularity` | `minute` |
| `metric` | `steps` (or `distance_km`, `energy_kcal` for a second Shortcut) |
| `lines` | the combined text |
| `coverage` | optional: a dictionary with `start` and `end`, the window you searched |

What Tread receives then looks like this:

```json
{ "schema": 1, "provider": "shortcuts", "device": "iPhone",
  "coverage": { "start": "2026-11-24T00:00:00+01:00", "end": "2026-11-25T14:05:00+01:00" },
  "granularity": "minute", "metric": "steps",
  "lines": "2026-11-25T09:00:00+01:00|2026-11-25T09:01:00+01:00|112|iPhone\n2026-11-25T09:01:00+01:00|2026-11-25T09:02:00+01:00|98|iPhone" }
```

Then make it run by itself: **Automation**, **New Automation**, and pick a trigger that happens while the phone is
unlocked: **App** (when you open an app you use every day) or **Charger** (when you plug it in). A time of day is a
bad trigger: if the phone is locked then, Health is locked too and nothing is sent. Choose **Run Immediately**.

When something is wrong, Tread refuses the whole batch and says exactly what, line by line, for example:

```
line 2, start: '2026-11-25T09:01:00' has no UTC offset; add it, like 2026-11-25T09:00:00+01:00, so the day is not guessed.
line 3: value '1,234' is not a plain number: use digits and an optional '.' for decimals, no thousands separators and no ',' for decimals.
```

The second one happens on iPhones set to a language that writes numbers with a comma or with thousands separators:
round the value first (Round Number) and put the rounded number in the line.

Optional `coverage` with `"mode": "replace"` tells Tread that the batch is the whole truth for that window and its
metric: samples of that metric from the same provider in that window that are not in the batch anymore are removed
(a batch of steps never touches the distance a second Shortcut sent, and the other way round). Every line must then
lie inside the window, and the window may be at most 31 days long (send a longer stretch in several batches).
Leave `mode` out to only add and update. The `provider` is your own name for the sender; the names Tread uses for
its other ways in (`apple-export-xml`, `health-auto-export`, `demo`, `trot`) are refused, so that a batch can never
change or remove what the export or Health Auto Export brought in.

A companion app can send the same thing as a list instead of lines:
`{ "samples": [ { "metric": "steps", "start": "…", "end": "…", "value": 112, "granularity": "minute", "origin": "iPhone", "id": "…" } ] }`.
In replace mode such a list speaks for the metrics it carries; `coverage.metrics` (for example `["steps"]`) names them
instead, and must be given when the list is empty (everything of that metric in the window was deleted on the phone).

## Double counting

The same walk is counted more than once. Walk on the treadmill with your phone in your pocket and a Watch on your
wrist, and the treadmill, the iPhone and the Watch each count those steps. Adding them up would give you three times
the walk.

Tread never adds sources together. It keeps every source's samples as they came, spreads each over the minutes it
covers, and for every minute takes the **largest** count of any one source: one person cannot take two sets of steps
in the same minute. The day's total is the sum of those minutes. So:

- **Phone in your pocket on the treadmill:** the treadmill and the phone both counted the walk; the minute gets the
  larger of the two, once.
- **Phone on the desk:** the treadmill's minutes come from the treadmill, the walk to the kitchen from the phone.
  Both count.
- **iPhone and Watch together:** whichever counted more in each minute.

The rule is only as exact as the buckets it gets. Raw samples from the export and minute buckets are exact enough;
hourly or daily buckets mean Tread can only tell that the true total lies between the larger and the sum of the two,
so use minute grouping when you can. A clock that is off by a few seconds between phone and Mac can add a few steps at
the edges of a walk.

Nothing is thrown away: the stored samples stay as each source sent them, and the merged total is worked out from
them every time, so a better rule later can recount your whole history.
