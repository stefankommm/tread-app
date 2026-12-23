// The local API's shapes. The backend (src/Tread.App) answers exactly these, in camelCase JSON.
// Times are ISO 8601 with offset; days are local calendar days as "YYYY-MM-DD".
//
// Every /api request carries the access token in the header X-Tread-Access (the page gets it from "#access=" in
// its address). Anything that is not 2xx answers a Problem.
//
//   GET    /api/state                         AppState
//   GET    /api/events                        text/event-stream; "event: state" with an AppState as data, on every
//                                             change and about once a second while a treadmill is connected
//   POST   /api/treadmill/connect             { deviceId?: number, candidate?: { driverId, deviceId } }  204; progress shows in the state
//                                             (a candidate must be one a scan found in the last 30 s, a saved device, or
//                                             one a driver without Bluetooth lists: else 404 Problem, "scan again")
//   POST   /api/treadmill/disconnect          204; also stops reconnecting until the next connect
//   POST   /api/treadmill/start | pause | end 204
//   PUT    /api/treadmill/speed               { kmh }  ->  { kmh } as applied
//                                             (only while the belt counts down or runs: idle, paused, slowing down or no
//                                             reading yet answer 409 Problem, and nothing is sent to the treadmill)
//   GET    /api/devices                       DevicesResponse
//   POST   /api/devices/scan                  204; scans for about 12 seconds
//   PATCH  /api/devices/{id}                  { name?, autoConnect? }  ->  SavedDevice
//   DELETE /api/devices/{id}                  204; forgets the device, its history stays
//   GET    /api/days?from=&to=                DaysResponse
//   GET    /api/days/{date}                   DayDetailResponse
//   GET    /api/sessions/{id}                 SessionDetail
//   PATCH  /api/sessions/{id}                 { note }  ->  SessionSummary
//   DELETE /api/sessions/{id}                 204
//   POST   /api/manual-entries                { date, steps, note? }  ->  ManualEntry
//   DELETE /api/manual-entries/{id}           204
//   GET    /api/stats                         Stats
//   GET    /api/settings                      Settings
//   PUT    /api/settings                      Settings  ->  Settings
//   GET    /api/sources                       SourcesResponse
//   POST   /api/import/apple-health           multipart "file" (export.zip or export.xml)  ->  ImportBatch
//                                             (at most 4 GB: 413 Problem)
//   DELETE /api/import/batches/{id}           204; removes what the batch brought in
//   POST   /api/ui/show-main | quit           204; the menu bar view's buttons
//   GET    /api/treadmill/switches            SwitchesResponse; the connected treadmill's own settings (poll it: not in AppState)
//   PUT    /api/treadmill/switches/{id}       { on }  ->  SwitchesResponse; 409 Problem when that switch is not available now
//   GET    /api/trot                          TrotStatus; Trot (another walking pad app) on this Mac, read only
//   POST   /api/import/trot                   ImportBatch; imports Trot's ended walks (read only, again adds only new ones)
//   PUT    /api/sources/apple-health/ingest   { enabled }  ->  SourcesResponse; takes effect at the next start
//   POST   /api/sources/apple-health/ingest/token  SourcesResponse with a new ingest token (the old one stops working)
//   GET    /api/v1/today[?format=text]        TodayV1 (or the step count as text/plain). For scripts and widgets:
//                                             NO access token, 127.0.0.1 only, never on the network port
//   HEAD   /api/v1/today                      200, no body: whether Tread runs (same rules as the GET)
//   GET    /api/devices/{id}/profile          DeviceProfile
//   PUT    /api/devices/{id}/profile          DeviceProfileUpdate  ->  DeviceProfile; only the fields sent change, null
//                                             goes back to the driver's or the device's value; 400 Problem for an unknown
//                                             field or a value out of range
//   GET    /api/devices/{id}/photo            the photo's bytes (image/jpeg | png | webp | heic) with an ETag and
//                                             Cache-Control "private, no-cache"; send If-None-Match for a 304. Needs the
//                                             access token like every /api route: fetch it with the header and show a
//                                             blob URL (an <img src> cannot send the header). 404 Problem without a photo
//   PUT    /api/devices/{id}/photo            the image as the raw body (any Content-Type), or multipart/form-data in a
//                                             field "file"  ->  DevicePhoto. JPEG, PNG, WebP or HEIC, told by its bytes;
//                                             at most 10 MB (413 Problem), anything else 400 Problem. Kept as sent
//   DELETE /api/devices/{id}/photo            204
//   PUT    /api/devices/{id}/incline          { on }  ->  InclineInfo; the user says the manual incline is raised (or
//                                             not). Any time, mid-walk too: the readings from then on are recorded at it.
//                                             409 Problem for on: true when the profile has no manual incline of a known
//                                             height (inclineAdjustment "manual" and maxInclinePercent > 0)
//   GET    /api/devices/{id}/maintenance      MaintenanceResponse
//   PUT    /api/devices/{id}/odometer         { beltHours: number | null, km: number | null }  ->  MaintenanceResponse;
//                                             the use before Tread, entered once (null clears a part)
//   POST   /api/devices/{id}/maintenance/log  MaintenanceEntryInput  ->  MaintenanceEntry
//   PATCH  /api/devices/{id}/maintenance/log/{entryId}  Partial<MaintenanceEntryInput>  ->  MaintenanceEntry; a new date
//                                             without atKm / atBeltHours takes the odometer of that day
//   DELETE /api/devices/{id}/maintenance/log/{entryId}  204

export type BeltState = "unknown" | "idle" | "starting" | "running" | "stopping" | "paused"

export type BluetoothState = "unknown" | "resetting" | "unsupported" | "unauthorized" | "poweredOff" | "poweredOn"

export type ConnectionPhase =
  /** Nothing connected and nothing being tried. */
  | "disconnected"
  /** Looking for a known or any supported treadmill. */
  | "scanning"
  | "connecting"
  | "connected"
  /** The link dropped; the app keeps trying to get it back. */
  | "reconnecting"

/** Where steps came from. More sources can appear later; treat unknown ones as "other". */
export type StepSource = "treadmill" | "apple-health" | "manual"

export interface Capabilities {
  minSpeedKmh: number
  maxSpeedKmh: number
  speedStepKmh: number
  canStart: boolean
  canPause: boolean
  canSetSpeed: boolean
  reportsSteps: boolean
  reportsEnergy: boolean
}

export interface ConnectedDevice {
  /** The saved device's id. */
  id: number
  driverId: string
  driverName: string
  name: string
  manufacturer: string | null
  model: string | null
  firmware: string | null
  capabilities: Capabilities
  details: Record<string, string>
  /** The device's profile in short: its product name, whether it has a photo, its incline. The same as
   * SavedDevice.profile. */
  profile: DeviceProfileSummary
}

export interface Telemetry {
  timestamp: string
  state: BeltState
  speedKmh: number
  /** Totals of the device's own session. */
  elapsedSeconds: number
  distanceKm: number
  energyKcal: number | null
  steps: number | null
  countdownSeconds: number | null
}

export interface Connection {
  phase: ConnectionPhase
  /** Why the last attempt failed, in words for the user; null when there is nothing to say. */
  problem: string | null
  device: ConnectedDevice | null
  /** Whether the app connects by itself when a known treadmill shows up. */
  autoConnect: boolean
  /** When the connected treadmill last sent a reading; null when none is connected or none came yet. */
  lastReadingAt: string | null
  /** Connected, but no reading for more than 6 seconds (the problem then says so). After 20 seconds the app drops
   * the link and reconnects. */
  stale: boolean
}

/** The walk being recorded right now. */
export interface LiveSession {
  id: number
  startedAt: string
  activeSeconds: number
  steps: number
  distanceKm: number
  energyKcal: number
  avgSpeedKmh: number
  maxSpeedKmh: number
  /** Speed over the last minutes, oldest first, about one point every 5 seconds, for the live chart. */
  speedTrail: number[]
  /** Of activeSeconds (belt time: the belt moving), the seconds someone was walking on it. The pad counts real
   * footfalls, so a belt left running with nobody on it adds belt time but no walking time. */
  walkingSeconds: number
  /** Times the link dropped and came back within this walk (nothing was counted twice). */
  interruptions: number
  /** energyKcal is Tread's figure: the pad's own with the incline added (see "Energy and incline" below); this is the
   * pad's own, as it counted it. The same as energyKcal when no incline applied. */
  deviceEnergyKcal: number
  /** The incline of the walk so far, in percent, averaged over its belt time (0 when flat). */
  inclinePercent: number
  /** The incline was changed during the walk (inclinePercent is then the average). */
  inclineMixed: boolean
}

export interface SourceTotals {
  steps: number
  distanceKm: number
  energyKcal: number
  activeSeconds: number
  /** Of activeSeconds (belt time), the seconds with someone walking on the belt. */
  walkingSeconds: number
}

export interface DaySummary {
  date: string
  /** Steps of the day after merging the sources (no step counted twice). */
  steps: number
  distanceKm: number
  energyKcal: number
  /** Seconds on the treadmill with the belt moving. */
  activeSeconds: number
  /** Number of treadmill sessions that touch this day. */
  sessions: number
  goal: number
  goalMet: boolean
  /** What each source counted by itself, before merging. Sources without data are left out. */
  bySource: Partial<Record<StepSource, SourceTotals>>
  /** Of activeSeconds (belt time), the seconds someone was walking on the belt. */
  walkingSeconds: number
}

/** Everything the live views need. Sent by GET /api/state and pushed by GET /api/events (event "state"). */
export interface AppState {
  now: string
  bluetooth: BluetoothState
  connection: Connection
  telemetry: Telemetry | null
  session: LiveSession | null
  today: DaySummary
  /** Days in a row, ending today or yesterday, on which the goal was met. */
  streakDays: number
  /** The connected treadmill's reminders, for a quiet note on Today; null when none is connected. */
  maintenance: MaintenanceSummary | null
  /** How long the belt has run without a real break, and whether that is past Settings.sessionAdvisoryMinutes. */
  beltRun: BeltRun
}

// ---- History -----------------------------------------------------------------------------------------------

export interface SessionSummary {
  id: number
  deviceId: number
  deviceName: string
  startedAt: string
  endedAt: string
  /** Still being recorded. */
  live: boolean
  activeSeconds: number
  steps: number
  distanceKm: number
  energyKcal: number
  avgSpeedKmh: number
  maxSpeedKmh: number
  /** The steps were worked out from distance: the device does not count them. */
  stepsEstimated: boolean
  note: string | null
  /** Of activeSeconds (belt time: the belt moving), the seconds someone was walking on it. */
  walkingSeconds: number
  /** Times the link dropped and came back within this walk. */
  interruptions: number
  /** The pad's own energy; energyKcal is Tread's, with the incline added. Equal for walks recorded before Tread knew
   * inclines, and for imports. */
  deviceEnergyKcal: number
  /** The incline that applied, in percent, averaged over the belt time (0 when flat or not known). */
  inclinePercent: number
  /** The incline was changed during the walk: the minutes carry each one's own. */
  inclineMixed: boolean
}

export interface MinutePoint {
  /** Start of the minute. */
  time: string
  steps: number
  distanceKm: number
  energyKcal: number
  activeSeconds: number
  avgSpeedKmh: number
  /** Of activeSeconds (belt time), the seconds with someone walking on the belt. */
  walkingSeconds: number
  /** The pad's own energy in this minute; energyKcal is Tread's, with the incline added. */
  deviceEnergyKcal: number
  /** The incline in this minute, in percent, averaged over its belt time. */
  inclinePercent: number
}

export interface SessionDetail extends SessionSummary {
  minutes: MinutePoint[]
}

export interface HourBucket {
  /** 0-23, local time. */
  hour: number
  /** Merged steps in this hour. */
  steps: number
  bySource: Partial<Record<StepSource, number>>
}

/** GET /api/days/{date} */
export interface DayDetailResponse {
  summary: DaySummary
  /** Always 24 entries. */
  hours: HourBucket[]
  sessions: SessionSummary[]
  manualEntries: ManualEntry[]
}

export interface ManualEntry {
  id: number
  date: string
  steps: number
  note: string | null
}

/** GET /api/days?from=YYYY-MM-DD&to=YYYY-MM-DD (both included): one entry per day, also for days without data. */
export interface DaysResponse {
  days: DaySummary[]
}

// ---- Trends ------------------------------------------------------------------------------------------------

export interface PeriodTotal {
  /** First day of the week or month. */
  start: string
  steps: number
  distanceKm: number
  energyKcal: number
  activeSeconds: number
  daysActive: number
  daysGoalMet: number
  /** Of activeSeconds (belt time), the seconds with someone walking on the belt. */
  walkingSeconds: number
}

export interface Stats {
  lifetime: SourceTotals & { sessions: number; daysActive: number; firstDay: string | null }
  currentStreakDays: number
  longestStreakDays: number
  bestDay: { date: string; steps: number } | null
  /** walkingSeconds: of activeSeconds (belt time), the seconds with someone walking on the belt. */
  longestSession: { id: number; startedAt: string; activeSeconds: number; steps: number; walkingSeconds: number } | null
  /** Averages over the last 7 and 30 days, counting days without data as zero. */
  avgSteps7: number
  avgSteps30: number
  /** The last 12 weeks, oldest first. */
  weeks: PeriodTotal[]
  /** The last 12 months, oldest first. */
  months: PeriodTotal[]
  /** Average steps by weekday over the last 12 weeks; index 0 is Monday. */
  weekdayAvgSteps: number[]
  /** Average treadmill steps by hour of day over the last 30 days; 24 entries. */
  hourAvgSteps: number[]
}

// ---- Devices and drivers -----------------------------------------------------------------------------------

export interface Driver {
  id: string
  name: string
  description: string
  transport: "bluetoothLe" | "virtual" | "other"
  version: string
  /** Built into the app, or loaded from the drivers folder. */
  builtIn: boolean
}

export interface SavedDevice {
  id: number
  driverId: string
  driverName: string
  /** The name the user gave it, or the device's own. */
  name: string
  model: string | null
  firmware: string | null
  lastConnectedAt: string | null
  autoConnect: boolean
  connected: boolean
  sessions: number
  steps: number
  /** The device's profile in short: its product name, whether it has a photo, its incline. */
  profile: DeviceProfileSummary
}

export interface FoundDevice {
  driverId: string
  driverName: string
  deviceId: string
  name: string
  rssi: number | null
  /** Already saved under this id, when it is. */
  savedDeviceId: number | null
}

/** GET /api/devices */
export interface DevicesResponse {
  saved: SavedDevice[]
  /** Filled while a scan runs and for a short while after. */
  found: FoundDevice[]
  scanning: boolean
  drivers: Driver[]
  /** Where driver files (.dll) are loaded from. */
  driversFolder: string
}

// ---- Settings ----------------------------------------------------------------------------------------------

export interface Settings {
  dailyStepGoal: number
  /** How the day's total is put together when the phone also counted steps. */
  mergeMode: "smart" | "sum"
  /** Used to estimate steps for treadmills that only report distance, in metres. */
  strideLengthM: number
  weekStartsOn: "monday" | "sunday"
  units: "metric" | "imperial"
  /** What the menu bar shows next to the icon. */
  menuBar: "steps" | "stepsAndSpeed" | "iconOnly"
  /** Connect by itself when a known treadmill is found. */
  autoConnect: boolean
  /** The speed the belt is set to right after starting, in km/h; null leaves the treadmill's own. Applied only to a
   * start from a still belt with no walk open, once it runs within 15 s: never on a resume, a second press or a
   * start from the remote. */
  startSpeedKmh: number | null
  /** After this many minutes of continuous belt time (pauses under 10 minutes do not break it) AppState.beltRun says
   * a break is advised. 0 is off; at most 600; 60 by default. Advice only: the belt is never stopped. */
  sessionAdvisoryMinutes: number
}

export interface ImportBatch {
  id: number
  source: StepSource
  fileName: string | null
  importedAt: string
  samples: number
  steps: number
  from: string | null
  to: string | null
}

/** GET /api/sources */
export interface SourcesResponse {
  appleHealth: {
    /** Whether any phone steps have been imported. */
    hasData: boolean
    lastImportAt: string | null
    lastSampleAt: string | null
    batches: ImportBatch[]
    /** For a phone on the same network to send steps to: the address, and the token it must send. Null while
     * receiving from the network is off. */
    ingest: { url: string; token: string } | null
    /** Receiving from the network was switched on or off since the start: it takes effect at the next start. */
    ingestPendingRestart: boolean
  }
}

// ---- Treadmill switches, Trot, scripts -----------------------------------------------------------------------

export type SwitchId = "beep" | "autoPause"

export interface TreadmillSwitchState {
  /** "beep": key and countdown beeps (off also mutes the countdown before the belt moves). "autoPause": the
   * treadmill stops the belt by itself a while after nobody is on it. */
  id: SwitchId
  /** The position last seen; false when not available. */
  on: boolean
  /** The treadmill has this switch and answers about it right now (some pads only answer while the belt is still). */
  available: boolean
}

/** GET /api/treadmill/switches, PUT /api/treadmill/switches/{id}. Always both switches, in this order. */
export interface SwitchesResponse {
  switches: TreadmillSwitchState[]
}

/** GET /api/trot: Trot, another app for this walking pad, found on this Mac. Nothing of Trot is ever written to. */
export interface TrotStatus {
  /** Trot's files (or a copy in Tread's imports folder) are on this Mac. */
  detected: boolean
  /** Trot's server answered just now. */
  running: boolean
  /** Trot is connected to the pad (a pad allows one app at a time). */
  connected: boolean
  /** Trot's version, when it is running. */
  version: string | null
  /** What an import would bring (ended walks, Trot's own counts; from and to are days, "YYYY-MM-DD"); null when
   * there is no readable database. */
  importable: { sessions: number; days: number; steps: number; from: string | null; to: string | null } | null
  /** The last import of Trot's walks, if any. */
  lastImport: ImportBatch | null
}

/** GET /api/v1/today, for scripts and widgets (no access token). */
export interface TodayV1 {
  date: string
  /** The Mac's time zone, as an IANA name ("Europe/Prague"). */
  timezone: string
  /** Today's steps after merging the sources, as everywhere in the app. */
  steps: number
  goal: number
  goalMet: boolean
  /** Of activeSeconds (belt time), the seconds with someone walking on the belt. */
  walkingSeconds: number
  activeSeconds: number
  distanceKm: number
  energyKcal: number
  sessions: number
  /** When these numbers were read. */
  asOf: string
  live: {
    connected: boolean
    /** The belt, null when no treadmill is connected or it sent nothing yet. */
    state: BeltState | null
    speedKmh: number | null
    lastReadingAt: string | null
    stale: boolean
  }
}

// ---- Device profile, photo, incline, maintenance --------------------------------------------------------------
//
// Energy and incline. A walking pad's kcal figure comes from speed and time only: it knows neither the incline (a
// manual one, fold-out feet, least of all) nor the walker's weight. While the incline applies, Tread scales each
// reading's energy by the ACSM walking equation's ratio (3.5 + 0.1 v + 1.8 v g) / (3.5 + 0.1 v), v the speed in metres
// per minute and g the grade as a fraction: 1 on the flat, about 1.32 at 3 km/h and 3 %, 1.4 at 6 km/h and 3 %. It
// needs no body weight (it cancels out). It is a population average for walking at 3-6 km/h WITHOUT holding on:
// holding the handles takes much of the climb off the legs, and the figure is then too high. "energyKcal" everywhere
// (sessions, minutes, days, stats, today) is Tread's figure; sessions and minutes also carry "deviceEnergyKcal", the
// pad's own. Walks recorded before this have both the same.

/** How a treadmill's incline is changed. "manual": by hand (fold-out feet), the pad cannot sense it, the user tells
 * Tread with PUT /api/devices/{id}/incline. "motorised": the pad sets and reports it. */
export type InclineAdjustment = "none" | "manual" | "motorised"

/** Where a profile value comes from, best first: what the user saved, what the driver knows about the model (its
 * product page and manual), what the device reported, Tread's default, nobody. */
export type ProfileSource = "user" | "driver" | "device" | "default" | "none"

/** One line of the specifications, as a person reads it ("Max speed", "6 km/h"). Any text the user likes. */
export interface DeviceSpec {
  label: string
  value: string
}

/** The incline of a device, and whether the user says it is raised. */
export interface InclineInfo {
  adjustment: InclineAdjustment
  /** The highest incline, in percent; null when not known. */
  maxPercent: number | null
  /** The user can switch it: adjustment "manual" with a maxPercent above 0. */
  switchable: boolean
  /** The user says it is raised. Remembered across restarts. */
  on: boolean
  /** The incline Tread records the readings at now: maxPercent while on and switchable, else 0. */
  appliedPercent: number
}

/** A device's profile in short, in SavedDevice and ConnectedDevice. */
export interface DeviceProfileSummary {
  /** The name it is sold under ("UREVO Spacewalk E3S"); at least the device's own model or name. */
  productName: string
  hasPhoto: boolean
  /** Changes whenever the photo does: fetch GET /api/devices/{id}/photo again when it differs from the one shown.
   * Null without a photo. */
  photoVersion: string | null
  incline: InclineInfo
}

/** The photo as stored (PUT's answer, and DeviceProfile.photo). */
export interface DevicePhoto {
  contentType: "image/jpeg" | "image/png" | "image/webp" | "image/heic"
  bytes: number
  updatedAt: string
  /** The same as DeviceProfileSummary.photoVersion, and the photo's ETag without the quotes. */
  version: string
}

/** What the driver alone knows about the model; null in DeviceProfile when it does not know it. For "reset to". */
export interface DriverModelProfile {
  productName: string
  specs: DeviceSpec[]
  maxInclinePercent: number | null
  inclineAdjustment: InclineAdjustment | null
  lubricationIntervalKm: number | null
  lubricationAdvice: string | null
  keepsPausedSessionMinutes: number | null
  /** Where the driver read it (a product page, a manual). */
  source: string | null
}

/** GET /api/devices/{id}/profile: the profile as it applies, each value from the best source that gives it. */
export interface DeviceProfile {
  deviceId: number
  productName: string
  productUrl: string | null
  /** "YYYY-MM-DD"; only the user knows it. */
  purchaseDate: string | null
  /** 24 unless the user says otherwise. */
  warrantyMonths: number
  /** In order. The user's list once saved (also an empty one), else the driver's, else what the device reported. */
  specs: DeviceSpec[]
  maxInclinePercent: number | null
  inclineAdjustment: InclineAdjustment
  /** Kilometres between two lubrications of the belt: the user's, the driver's (the URTM028 manual: 200), or 200. */
  lubricationIntervalKm: number
  /** How to lubricate it, from the driver ("5-10 ml ... at the centre of the deck"); null when not known. */
  lubricationAdvice: string | null
  /** How long the pad keeps a paused walk before it zeroes its counters, from the driver; read only. */
  keepsPausedSessionMinutes: number | null
  /** Where the driver read its facts. */
  factsSource: string | null
  sources: {
    productName: ProfileSource
    productUrl: ProfileSource
    purchaseDate: ProfileSource
    warrantyMonths: ProfileSource
    specs: ProfileSource
    maxInclinePercent: ProfileSource
    inclineAdjustment: ProfileSource
    lubricationIntervalKm: ProfileSource
  }
  driverProfile: DriverModelProfile | null
  photo: DevicePhoto | null
  incline: InclineInfo
}

/** PUT /api/devices/{id}/profile. Send only what changes; null goes back to the driver's or the device's value.
 * Limits: productName up to 100 characters; productUrl an http(s) address up to 500; purchaseDate "YYYY-MM-DD";
 * warrantyMonths a whole number 0-240; specs up to 50, label 1-60 and value up to 200 characters (trimmed);
 * maxInclinePercent 0-40; lubricationIntervalKm 10-10000. */
export interface DeviceProfileUpdate {
  productName?: string | null
  productUrl?: string | null
  purchaseDate?: string | null
  warrantyMonths?: number | null
  specs?: DeviceSpec[] | null
  maxInclinePercent?: number | null
  inclineAdjustment?: InclineAdjustment | null
  lubricationIntervalKm?: number | null
}

export type MaintenanceKind = "lubrication" | "belt-adjust" | "cleaning" | "note"

export interface MaintenanceEntry {
  id: number
  deviceId: number
  kind: MaintenanceKind
  /** The local day it was done, "YYYY-MM-DD". */
  date: string
  /** The odometer then: given by the user, or worked out for the end of that day. */
  atKm: number
  atBeltHours: number
  /** For a lubrication, in ml. */
  amountMl: number | null
  note: string | null
}

/** POST /api/devices/{id}/maintenance/log (kind required), PATCH (any of them). date defaults to today; atKm and
 * atBeltHours to the odometer at the end of that day (back-dating works). Limits: atKm 0-1000000, atBeltHours
 * 0-100000, amountMl 0-1000, note up to 1000 characters. */
export interface MaintenanceEntryInput {
  kind: MaintenanceKind
  date?: string
  atKm?: number | null
  atBeltHours?: number | null
  amountMl?: number | null
  note?: string | null
}

export type LubricationState =
  /** Not due for a while. */
  | "ok"
  /** In the last tenth before it is due, by km (from 180 of 200) or by time (the last ~9 days of 3 months). */
  | "soon"
  /** The interval is reached (km or 3 months, whichever first). */
  | "due"
  /** More than a tenth past it (from 220 of 200 km, or ~9 days past the 3 months). */
  | "overdue"

/** GET /api/devices/{id}/maintenance */
export interface MaintenanceResponse {
  deviceId: number
  /** The device's lifetime use: what Tread recorded on it (imported Trot walks are not counted) plus the amount entered
   * once for the time before Tread. Walking hours count the entered hours too (before Tread nothing told them apart). */
  odometer: {
    beltHours: number
    walkingHours: number
    km: number
    recorded: { beltHours: number; walkingHours: number; km: number }
    /** As entered with PUT /api/devices/{id}/odometer; 0 when not entered. */
    beforeTread: { beltHours: number; km: number }
    /** The purchase date, else the first recorded walk, else the day Tread first saw the device. */
    firstUse: string
  }
  lubrication: {
    state: LubricationState
    /** No lubrication is in the log: counted from firstUse, with everything on the odometer. */
    neverLogged: boolean
    /** The day of the last lubrication (latest date, then highest km), or firstUse. */
    since: string
    kmSince: number
    beltHoursSince: number
    intervalKm: number
    /** Negative once past. */
    kmUntilDue: number
    /** since + 3 months. */
    dueBy: string
    /** Negative once past. */
    daysUntilDue: number
    /** How to do it, from the driver; null when not known. */
    advice: string | null
  }
  /** Null without a purchase date. */
  warranty: {
    purchaseDate: string
    months: number
    /** The first day it no longer covers. */
    endsOn: string
    /** In the warranty's last 3 months (from month 21 of 24): time to report anything odd. */
    reminder: boolean
    expired: boolean
    /** Negative once over. */
    daysLeft: number
  } | null
  /** Latest first (date, then km). */
  log: MaintenanceEntry[]
}

/** AppState.maintenance: the connected device's reminders in short. Up to 10 seconds old while walking. */
export interface MaintenanceSummary {
  deviceId: number
  lubrication: { state: LubricationState; kmUntilDue: number; daysUntilDue: number; neverLogged: boolean }
  warrantyReminder: boolean
}

/** AppState.beltRun. Information only: Tread never stops the belt. */
export interface BeltRun {
  /** Seconds the belt moved since the run began (pauses not counted); 0 when there is no run. */
  seconds: number
  /** When the run began; null when there is none. A pause of 10 minutes or more ends a run. */
  startedAt: string | null
  /** The belt is moving now. */
  running: boolean
  /** Settings.sessionAdvisoryMinutes (0: off). */
  advisoryMinutes: number
  /** seconds has reached advisoryMinutes (never when off): suggest a 15-30 minute break. */
  advisoryPassed: boolean
}

export interface Problem {
  /** What went wrong, in words for the user. */
  message: string
}
