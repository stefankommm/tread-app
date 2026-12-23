/**
 * The mock app: everything the backend would hold (history, devices, settings, sources) and a simulated treadmill
 * that behaves like the URTM028: a 3-2-1 countdown before the belt moves, speed changes that take a moment to
 * arrive, a ramp down on pause, counters that tick once a second.
 */
import type {
  AppState,
  BeltState,
  BluetoothState,
  ConnectedDevice,
  Connection,
  DayDetailResponse,
  DeviceProfileSummary,
  Driver,
  FoundDevice,
  ImportBatch,
  LiveSession,
  SavedDevice,
  SessionDetail,
  SessionSummary,
  Settings,
  SourcesResponse,
  SwitchesResponse,
  SwitchId,
  Telemetry,
  TodayV1,
  TrotStatus,
} from "@/lib/api-types"
import { addDaysToKey, dayKey } from "@/lib/dates"
import {
  addSession,
  cadence,
  DEVICE,
  generateHistory,
  hourBuckets,
  kcalPerMinute,
  type MockDay,
  newSessionId,
  round2,
  summarize,
  toIso,
} from "./history"
import { advisoryFromAddress, beltRunFromAddress, type CareWalk, MockBeltRun, MockCare } from "./maintenance"
import { inclineFactor, minuteIncline, MockProfiles, profileFromAddress } from "./profile"
import { type ScenarioSetup, settingsFromAddress, trotFromAddress, type TrotScenario } from "./scenarios"
import { computeStats } from "./stats"
import { addTrotWalks, removeTrotWalks, TROT_STEPS } from "./trot"

/** A refusal, answered as a Problem with this status. */
export class MockProblem extends Error {
  readonly status: number
  constructor(status: number, message: string) {
    super(message)
    this.status = status
  }
}

const CAPS: ConnectedDevice["capabilities"] = {
  minSpeedKmh: 1,
  maxSpeedKmh: 6,
  speedStepKmh: 0.1,
  canStart: true,
  canPause: true,
  canSetSpeed: true,
  reportsSteps: true,
  reportsEnergy: true,
}

const DRIVERS: Driver[] = [
  {
    id: "urevo",
    name: "Urevo walking pads",
    description: "Urevo Spacewalk and CyberPad pads (URTM028 and relatives) over Bluetooth LE.",
    transport: "bluetoothLe",
    version: "1.0.0",
    builtIn: true,
  },
  {
    id: "simulator",
    name: "Simulated treadmill",
    description: "A treadmill that exists only in the app, for trying things out.",
    transport: "virtual",
    version: "1.0.0",
    builtIn: true,
  },
]

const TRAIL_POINTS = 120
const TRAIL_EVERY_S = 5
// The app's own words while the pad is silent (ConnectionProblems.NotAnswering).
const NOT_ANSWERING = "The treadmill is not answering. If it went to standby, wake it with its remote."

interface Belt {
  state: BeltState
  speed: number
  target: number
  countdown: number | null
  elapsed: number
  distance: number
  energy: number
  steps: number
  /** Someone is walking on it: without, the running belt adds time, distance and energy but no steps. */
  walker: boolean
}

interface Live {
  id: number
  startedAt: Date
  activeSeconds: number
  steps: number
  distanceKm: number
  energyKcal: number
  maxSpeedKmh: number
  walkingSeconds: number
  interruptions: number
  trail: number[]
  sinceTrail: number
  /** Steps per hour of today, for the hour strip while the walk is still open. */
  hours: number[]
}

/** The mock's pad as its profile has it: no photo, a flat deck. */
const FLAT_PROFILE: DeviceProfileSummary = {
  productName: "UREVO Spacewalk E3S",
  hasPhoto: false,
  photoVersion: null,
  incline: { adjustment: "none", maxPercent: null, switchable: false, on: false, appliedPercent: 0 },
}

/** Why no speed goes to the belt in this state (TreadmillService.NotMoving, the same words); null when it may. */
function speedRefusal(state: BeltState | null): string | null {
  switch (state) {
    case "starting":
    case "running":
      return null
    case "idle":
      return "Start the belt first: a speed is set only while it runs."
    case "paused":
      return "The belt is paused: start it again, then set the speed."
    case "stopping":
      return "The belt is stopping: start it again once it has stopped, then set the speed."
    default:
      return "The treadmill has not said yet what its belt is doing: try again in a moment."
  }
}

const idleBelt = (): Belt => ({ state: "idle", speed: 0, target: 2.5, countdown: null, elapsed: 0, distance: 0, energy: 0, steps: 0, walker: true })

export class World {
  settings: Settings = {
    dailyStepGoal: 10_000,
    mergeMode: "smart",
    strideLengthM: 0.7,
    weekStartsOn: "monday",
    units: "metric",
    menuBar: "steps",
    autoConnect: true,
    startSpeedKmh: 2.5,
    sessionAdvisoryMinutes: 60,
  }
  bluetooth: BluetoothState
  connection: Connection
  belt: Belt = idleBelt()
  live: Live | null = null
  days: Map<string, MockDay>
  saved: SavedDevice[]
  found: FoundDevice[] = []
  scanning = false
  batches: ImportBatch[]
  /** The pad's own switches, as last set. */
  switches: Record<SwitchId, boolean> = { beep: true, autoPause: true }
  /** The pad went silent (the link stays up): readings stop until it answers again. */
  silent = false
  /** The last reading while the pad was answering, kept as the backend keeps it. */
  private lastTelemetry: Telemetry | null = null
  trot: TrotScenario
  /** Trot's walks once imported, and the batch that brought them. */
  private trotImport: { batch: ImportBatch; walks: SessionSummary[] } | null = null
  /** Receiving from the network: whether it is listening now, and the stored choice for the next start. */
  private ingest: { listening: boolean; stored: boolean; token: string }
  /** Each treadmill's odometer, maintenance log and reminders (mock/maintenance.ts). */
  care: MockCare
  /** How long the belt has run without a 10-minute break. */
  beltRun = new MockBeltRun()
  /** Each treadmill's profile, photo and manual incline (mock/profile.ts, ?profile=). */
  profiles = new MockProfiles(profileFromAddress())
  private listeners = new Set<(state: AppState) => void>()
  private timers: ReturnType<typeof setTimeout>[] = []
  private readonly failConnect: boolean
  private readonly caps: ConnectedDevice["capabilities"]
  private readonly padSwitches: boolean

  constructor(setup: ScenarioSetup) {
    const now = new Date()
    const today = dayKey(now)
    const minute = now.getHours() * 60 + now.getMinutes()
    this.settings = settingsFromAddress(this.settings)
    this.days = setup.empty ? new Map() : generateHistory(today, minute, setup.todaySteps)
    this.saved = setup.empty
      ? []
      : [
          {
            id: DEVICE.id,
            driverId: "urevo",
            driverName: DRIVERS[0].name,
            name: DEVICE.name,
            model: "URTM028",
            firmware: "1.2.0",
            lastConnectedAt: toIso(new Date(now.getTime() - 26 * 3600_000)),
            autoConnect: true,
            connected: false,
            sessions: 0,
            steps: 0,
            profile: FLAT_PROFILE,
          },
        ]
    this.saved = this.profiles.apply(this.saved, this.days)
    this.batches = setup.empty
      ? []
      : [
          {
            id: 1,
            source: "apple-health",
            fileName: "export.zip",
            importedAt: toIso(new Date(now.getTime() - 3 * 86400_000)),
            samples: 48_213,
            steps: 1_204_311,
            from: addDaysToKey(today, -119),
            to: addDaysToKey(today, -3),
          },
        ]
    this.bluetooth = setup.bluetooth
    this.failConnect = setup.failConnect
    this.caps = { ...CAPS, reportsEnergy: setup.reportsEnergy }
    this.padSwitches = setup.switches
    // ?ingest in the address shows receiving from the network as switched on.
    const listening = new URLSearchParams(location.search).has("ingest")
    this.ingest = { listening, stored: listening, token: "tq7Vh2c9XkPz4mRw8LsN3bYd" }
    this.trot = setup.empty ? "none" : trotFromAddress()
    if (this.trot === "imported") this.importTrot(new Date(now.getTime() - 2 * 86400_000))
    this.connection = { phase: "disconnected", problem: setup.problem, device: null, autoConnect: this.settings.autoConnect, lastReadingAt: null, stale: false }
    if (setup.connected) this.attach()
    if (setup.phase === "reconnecting") this.connection = { ...this.connection, phase: "reconnecting", device: null }
    if (setup.belt === "running" || setup.belt === "paused") this.openWalk(setup.belt, now)
    this.settings = advisoryFromAddress(this.settings)
    // The purchase date and the lubrication interval are the profile's (mock/profile.ts); &care= and &warranty= set them.
    this.care = new MockCare(
      this.saved.map((s) => s.id),
      (id) => this.careWalks(id),
      (id) => this.profiles.profile(id),
      (id, purchaseDate) => {
        try {
          this.profiles.update(id, { purchaseDate })
        } catch {
          // Not a device the profile mock knows.
        }
      },
    )
    // The walk under way is the belt run so far, unless ?beltrun= asks for a longer one.
    const run = beltRunFromAddress() ?? (setup.belt === "running" ? 24 : setup.belt === "paused" ? 18 : null)
    if (run !== null && setup.connected) this.beltRun.seed(run, setup.belt === "running")
    if (setup.staleAfterMs !== null) setTimeout(() => this.setSilent(true), setup.staleAfterMs)
    window.setInterval(() => this.tick(), 1000)
  }

  // ---- the live state --------------------------------------------------------------------------------------

  state(): AppState {
    const now = new Date()
    const today = this.day(dayKey(now))
    return {
      now: toIso(now),
      bluetooth: this.bluetooth,
      connection: this.profiles.freshConnection(this.connection),
      telemetry: this.telemetry(now),
      session: this.liveSession(),
      today: summarize(today, this.settings.dailyStepGoal, this.liveSummary()),
      streakDays: this.stats().currentStreakDays,
      maintenance: this.connection.phase === "connected" && this.connection.device ? this.care.summary(this.connection.device.id) : null,
      beltRun: this.beltRun.state(this.settings.sessionAdvisoryMinutes),
    }
  }

  /** The walks Tread recorded on a treadmill, the one under way included, for its odometer. */
  private careWalks(deviceId: number): CareWalk[] {
    const live = this.liveSummary()
    const sessions = [...[...this.days.values()].flatMap((d) => d.sessions), ...(live ? [live.session] : [])]
    return sessions
      .filter((s) => s.deviceId === deviceId)
      .map((s) => ({ date: dayKey(new Date(s.startedAt)), km: s.distanceKm, beltHours: s.activeSeconds / 3600, walkingHours: s.walkingSeconds / 3600 }))
  }

  subscribe(listener: (state: AppState) => void) {
    this.listeners.add(listener)
    return () => this.listeners.delete(listener)
  }

  private emit() {
    if (this.listeners.size === 0) return
    const state = this.state()
    for (const listener of this.listeners) listener(state)
  }

  private telemetry(now: Date): Telemetry | null {
    if (this.connection.phase !== "connected") return null
    if (this.silent) return this.lastTelemetry
    const b = this.belt
    return {
      timestamp: toIso(now),
      state: b.state,
      speedKmh: round1(b.speed),
      elapsedSeconds: Math.floor(b.elapsed),
      distanceKm: round2(b.distance),
      energyKcal: Math.round(b.energy * 10) / 10,
      steps: Math.floor(b.steps),
      countdownSeconds: b.countdown,
    }
  }

  private liveSession(): LiveSession | null {
    const l = this.live
    if (!l) return null
    return {
      id: l.id,
      startedAt: toIso(l.startedAt),
      activeSeconds: Math.floor(l.activeSeconds),
      steps: Math.floor(l.steps),
      distanceKm: round2(l.distanceKm),
      energyKcal: Math.round(l.energyKcal),
      avgSpeedKmh: l.activeSeconds > 0 ? round1(l.distanceKm / (l.activeSeconds / 3600)) : 0,
      maxSpeedKmh: round1(l.maxSpeedKmh),
      speedTrail: l.trail.slice(),
      walkingSeconds: Math.floor(l.walkingSeconds),
      interruptions: l.interruptions,
      // The pad's own energy and the incline so far (mock/profile.ts); a flat walk has both energies the same.
      deviceEnergyKcal: Math.round(this.profiles.walk(l.id)?.deviceKcal ?? l.energyKcal),
      inclinePercent: this.profiles.walk(l.id)?.inclinePercent ?? 0,
      inclineMixed: this.profiles.walk(l.id)?.inclineMixed ?? false,
    }
  }

  private liveSummary(): { hours: number[]; session: SessionSummary } | undefined {
    const s = this.liveSession()
    if (!s || !this.live) return undefined
    return { hours: this.live.hours.map(Math.floor), session: this.sessionSummaryOfLive(s) }
  }

  private sessionSummaryOfLive(s: LiveSession): SessionSummary {
    return {
      id: s.id,
      deviceId: DEVICE.id,
      deviceName: DEVICE.name,
      startedAt: s.startedAt,
      endedAt: toIso(new Date()),
      live: true,
      activeSeconds: s.activeSeconds,
      steps: s.steps,
      distanceKm: s.distanceKm,
      energyKcal: s.energyKcal,
      avgSpeedKmh: s.avgSpeedKmh,
      maxSpeedKmh: s.maxSpeedKmh,
      stepsEstimated: !this.caps.reportsSteps,
      note: null,
      walkingSeconds: s.walkingSeconds,
      interruptions: s.interruptions,
      deviceEnergyKcal: s.deviceEnergyKcal,
      inclinePercent: s.inclinePercent,
      inclineMixed: s.inclineMixed,
    }
  }

  // ---- the simulated treadmill -----------------------------------------------------------------------------

  private tick() {
    const b = this.belt
    if (this.connection.phase === "connected" && !this.silent) {
      if (b.state === "starting") {
        b.countdown = (b.countdown ?? 3) - 1
        if (b.countdown <= 0) {
          b.countdown = null
          b.state = "running"
          b.speed = Math.min(b.target, 1.5)
        }
      } else if (b.state === "running") {
        // The belt reaches a new speed over a second or two, as the real one does.
        const delta = b.target - b.speed
        b.speed = Math.abs(delta) <= 0.5 ? b.target : b.speed + Math.sign(delta) * 0.5
        this.walk(1)
      } else if (b.state === "stopping") {
        b.speed = Math.max(0, b.speed - 0.4)
        this.walk(1)
        if (b.speed === 0) b.state = this.pendingEnd ? "idle" : "paused"
        if (b.state === "idle") this.closeWalk()
      }
      const now = new Date()
      this.beltRun.add(b.speed > 0, now.getTime())
      this.lastTelemetry = this.telemetry(now)
      this.connection = { ...this.connection, lastReadingAt: toIso(now) }
    }
    this.emit()
  }

  private pendingEnd = false

  private walk(seconds: number) {
    const b = this.belt
    const l = this.live
    const km = (b.speed * seconds) / 3600
    const steps = b.walker && b.speed > 0 ? (cadence(b.speed) * seconds) / 60 : 0
    const kcal = (kcalPerMinute(b.speed) * seconds) / 60
    b.elapsed += seconds
    b.distance += km
    b.energy += kcal
    b.steps += steps
    if (!l) return
    l.activeSeconds += seconds
    l.distanceKm += km
    // Tread's energy is the pad's own with the incline added; the pad's own is kept beside it.
    const incline = this.profiles.appliedPercent(this.connection.device?.id ?? DEVICE.id)
    this.profiles.record(l.id, seconds, kcal, incline)
    l.energyKcal += kcal * inclineFactor(b.speed, incline)
    l.steps += steps
    if (b.walker) l.walkingSeconds += seconds
    l.maxSpeedKmh = Math.max(l.maxSpeedKmh, b.speed)
    l.hours[new Date().getHours()] += steps
    l.sinceTrail += seconds
    if (l.sinceTrail >= TRAIL_EVERY_S) {
      l.sinceTrail = 0
      l.trail.push(round1(b.speed))
      if (l.trail.length > TRAIL_POINTS) l.trail.shift()
    }
  }

  /** A walk that was already going when the page opened: `running` for 24 minutes, or `paused` after 18. */
  private openWalk(kind: "running" | "paused", now: Date) {
    const minutes = kind === "running" ? 24 : 18
    const speed = 3.2
    const startedAt = new Date(now.getTime() - (minutes + 2) * 60_000)
    const trail = Array.from({ length: TRAIL_POINTS }, (_, i) => {
      const t = i / TRAIL_POINTS
      return round1(t < 0.25 ? 2.6 : t < 0.55 ? 3.0 + Math.sin(i / 3) * 0.05 : t < 0.7 ? 3.6 : 3.2)
    })
    const steps = cadence(speed) * minutes
    this.live = {
      id: newSessionId(),
      startedAt,
      activeSeconds: minutes * 60,
      steps,
      distanceKm: (speed * minutes) / 60,
      energyKcal: kcalPerMinute(speed) * minutes,
      maxSpeedKmh: 3.6,
      walkingSeconds: minutes * 60,
      // The link dropped once during this walk and came back: nothing was lost.
      interruptions: kind === "running" ? 1 : 0,
      trail,
      sinceTrail: 0,
      hours: Array.from({ length: 24 }, () => 0),
    }
    const h = now.getHours()
    const inThisHour = Math.min(minutes, now.getMinutes())
    this.live.hours[h] = cadence(speed) * inThisHour
    if (h > 0) this.live.hours[h - 1] = steps - this.live.hours[h]
    this.belt = {
      state: kind,
      speed: kind === "running" ? speed : 0,
      target: speed,
      countdown: null,
      elapsed: minutes * 60,
      distance: this.live.distanceKm,
      energy: this.live.energyKcal,
      steps,
      walker: true,
    }
    // Recorded at the incline that applies now (?profile=incline-on: 3 % all along); the belt keeps the pad's own.
    const incline = this.profiles.appliedPercent(this.saved[0]?.id ?? DEVICE.id)
    this.profiles.record(this.live.id, minutes * 60, this.live.energyKcal, incline)
    this.live.energyKcal *= inclineFactor(speed, incline)
  }

  private closeWalk() {
    const l = this.live
    const finished = this.liveSession()
    this.pendingEnd = false
    this.belt = { ...idleBelt(), target: this.belt.target }
    this.live = null
    if (!l || !finished || l.activeSeconds < 1) return
    const today = this.day(dayKey(new Date()))
    for (let h = 0; h < 24; h++) today.hours[h].t += Math.floor(l.hours[h])
    today.sessions.push({ ...this.sessionSummaryOfLive(finished), live: false })
  }

  private attach() {
    const device = this.saved[0] ?? null
    // What the device says about itself, by ?profile= (mock/profile.ts); the URTM028 when nothing is saved.
    const facts = device ? this.profiles.facts(device.id) : null
    const connected: ConnectedDevice = {
      id: device?.id ?? DEVICE.id,
      driverId: facts?.driverId ?? "urevo",
      driverName: facts?.driverName ?? DRIVERS[0].name,
      name: device?.name ?? DEVICE.name,
      manufacturer: facts ? facts.manufacturer : "Urevo",
      model: facts ? facts.model : "URTM028",
      firmware: facts ? facts.firmware : "1.2.0",
      capabilities: this.caps,
      details: facts?.details ?? { Protocol: "Urevo serial over BLE (FFF0)", Address: "6C:4E:21:9A:0F:33" },
      profile: device?.profile ?? FLAT_PROFILE,
    }
    this.connection = { phase: "connected", problem: null, device: connected, autoConnect: this.settings.autoConnect, lastReadingAt: toIso(new Date()), stale: false }
    this.saved = this.saved.map((s) => ({ ...s, connected: s.id === connected.id, lastConnectedAt: s.id === connected.id ? toIso(new Date()) : s.lastConnectedAt }))
  }

  private later(ms: number, f: () => void) {
    this.timers.push(setTimeout(() => {
      f()
      this.emit()
    }, ms))
  }

  // ---- commands --------------------------------------------------------------------------------------------

  connect() {
    if (this.bluetooth === "poweredOff") throw new MockProblem(409, "Bluetooth is off. Turn it on in Control Center, then connect again.")
    if (this.bluetooth === "unauthorized")
      throw new MockProblem(409, "Tread may not use Bluetooth. Allow it in System Settings → Privacy & Security → Bluetooth.")
    if (this.connection.phase === "connected") return
    this.connection = { ...this.connection, phase: "scanning", problem: null }
    if (this.failConnect || this.trot === "running") {
      this.later(3200, () => {
        this.connection = {
          ...this.connection,
          phase: "disconnected",
          problem:
            this.trot === "running"
              ? "The treadmill did not answer. Another app may be connected to it: a walking pad talks to one app at a time."
              : "No treadmill answered. Make sure it is switched on, close to this Mac, and not connected to the phone app.",
        }
      })
      return
    }
    this.later(1600, () => (this.connection = { ...this.connection, phase: "connecting" }))
    this.later(2900, () => this.attach())
  }

  disconnect() {
    this.connection = { phase: "disconnected", problem: null, device: null, autoConnect: this.connection.autoConnect, lastReadingAt: null, stale: false }
    this.silent = false
    this.saved = this.saved.map((s) => ({ ...s, connected: false }))
    if (this.live) {
      this.pendingEnd = true
      this.closeWalk()
    }
    this.belt = idleBelt()
  }

  private requireConnected() {
    if (this.connection.phase !== "connected") throw new MockProblem(409, "No treadmill is connected.")
    if (this.silent) throw new MockProblem(409, NOT_ANSWERING)
  }

  start() {
    this.requireConnected()
    const b = this.belt
    if (b.state === "running" || b.state === "starting") return
    if (b.state === "idle") {
      b.target = this.settings.startSpeedKmh ?? b.target
      this.live = {
        id: newSessionId(),
        startedAt: new Date(),
        activeSeconds: 0,
        steps: 0,
        distanceKm: 0,
        energyKcal: 0,
        maxSpeedKmh: 0,
        walkingSeconds: 0,
        interruptions: 0,
        trail: [],
        sinceTrail: 0,
        hours: Array.from({ length: 24 }, () => 0),
      }
    }
    b.state = "starting"
    b.countdown = 3
  }

  pause() {
    this.requireConnected()
    const b = this.belt
    if (b.state === "starting") {
      b.state = "paused"
      b.countdown = null
      return
    }
    if (b.state === "running") b.state = "stopping"
  }

  end() {
    this.requireConnected()
    if (!this.live) return
    if (this.belt.state === "running" || this.belt.state === "starting") {
      this.pendingEnd = true
      this.belt.state = "stopping"
      this.belt.countdown = null
      return
    }
    this.closeWalk()
  }

  setSpeed(kmh: number) {
    this.requireConnected()
    if (!Number.isFinite(kmh)) throw new MockProblem(400, "The speed must be a number.")
    // As TreadmillService.SetSpeedAsync: only while the belt counts down or runs; nothing goes to the treadmill else.
    const refusal = speedRefusal(this.silent ? (this.lastTelemetry?.state ?? null) : this.belt.state)
    if (refusal) throw new MockProblem(409, refusal)
    const { minSpeedKmh, maxSpeedKmh, speedStepKmh } = this.caps
    const applied = round1(Math.min(maxSpeedKmh, Math.max(minSpeedKmh, Math.round(kmh / speedStepKmh) * speedStepKmh)))
    this.belt.target = applied
    return { kmh: applied }
  }

  /** The handset remote changed the speed: what the page must follow without having asked. */
  remoteSpeed(kmh: number) {
    this.belt.target = round1(kmh)
  }

  /** Steps off the belt (or back on): a running belt with nobody on it adds belt time, distance and energy only. */
  stepOff(off = true) {
    this.belt.walker = !off
  }

  /**
   * The pad stops answering (true) while the link stays up, or answers again (false). The connection says so, the
   * readings stop where they were, and the recorder counts nothing until it is back.
   */
  setSilent(silent: boolean) {
    if (this.connection.phase !== "connected") return
    this.silent = silent
    this.connection = { ...this.connection, stale: silent, problem: silent ? NOT_ANSWERING : null }
    // Back after a silence counts as the link coming back within the walk.
    if (!silent && this.live) this.live.interruptions++
    this.emit()
  }

  // ---- the pad's own switches ------------------------------------------------------------------------------

  switchStates(): SwitchesResponse {
    const answers = this.connection.phase === "connected" && this.padSwitches && !this.silent
    const ids: SwitchId[] = ["beep", "autoPause"]
    return { switches: ids.map((id) => ({ id, on: answers && this.switches[id], available: answers })) }
  }

  setSwitch(id: string, on: unknown) {
    if (id !== "beep" && id !== "autoPause") throw new MockProblem(404, "There is no such setting: use beep or autoPause.")
    if (typeof on !== "boolean") throw new MockProblem(400, "Send { on: true } or { on: false }.")
    this.requireConnected()
    if (!this.padSwitches) throw new MockProblem(409, "The treadmill does not answer about this setting.")
    this.switches[id] = on
    return this.switchStates()
  }

  // ---- history ---------------------------------------------------------------------------------------------

  day(date: string): MockDay {
    let d = this.days.get(date)
    if (!d) {
      d = { date, hours: Array.from({ length: 24 }, () => ({ t: 0, p: 0, overlap: 0 })), sessions: [], manual: [] }
      if (date <= dayKey(new Date())) this.days.set(date, d)
    }
    return d
  }

  summaries(from: string, to: string) {
    const out = []
    const today = dayKey(new Date())
    for (let d = from; d <= to; d = addDaysToKey(d, 1)) {
      out.push(summarize(this.day(d), this.settings.dailyStepGoal, d === today ? this.liveSummary() : undefined))
      if (out.length > 800) throw new MockProblem(400, "Ask for at most two years at a time.")
    }
    return out
  }

  dayDetail(date: string): DayDetailResponse {
    const day = this.day(date)
    const live = date === dayKey(new Date()) ? this.liveSummary() : undefined
    return {
      summary: summarize(day, this.settings.dailyStepGoal, live),
      hours: hourBuckets(day, live?.hours),
      sessions: [...day.sessions, ...(live ? [live.session] : [])],
      manualEntries: day.manual,
    }
  }

  private findSession(id: number): { day: MockDay; session: SessionSummary } {
    for (const day of this.days.values()) {
      const session = day.sessions.find((s) => s.id === id)
      if (session) return { day, session }
    }
    const live = this.liveSummary()
    if (live && live.session.id === id) return { day: this.day(dayKey(new Date())), session: live.session }
    throw new MockProblem(404, "There is no such walk.")
  }

  sessionDetail(id: number): SessionDetail {
    const { session } = this.findSession(id)
    const start = new Date(session.startedAt).getTime()
    const count = Math.max(1, Math.round(session.activeSeconds / 60))
    // The minutes walked come first; a belt left running after stepping off fills the last ones, without steps.
    const walked = Math.round(session.walkingSeconds / 60)
    const minutes = Array.from({ length: count }, (_, i) => {
      const speed = round1(session.avgSpeedKmh + Math.sin(i / 4) * 0.2)
      const walking = i < walked
      // A walk on the incline (mock/profile.ts): each minute at its own, Tread's energy with it added.
      const { inclinePercent } = minuteIncline(session, i, count, 3)
      return {
        time: toIso(new Date(start + i * 60_000)),
        steps: walking ? Math.round(cadence(speed)) : 0,
        distanceKm: round2(speed / 60),
        energyKcal: Math.round(kcalPerMinute(speed) * inclineFactor(speed, inclinePercent) * 10) / 10,
        activeSeconds: 60,
        avgSpeedKmh: speed,
        walkingSeconds: walking ? 60 : 0,
        deviceEnergyKcal: Math.round(kcalPerMinute(speed) * 10) / 10,
        inclinePercent,
      }
    })
    return { ...session, minutes }
  }

  updateSession(id: number, note: string | null) {
    const { session } = this.findSession(id)
    if (session.live) throw new MockProblem(409, "The walk is still being recorded.")
    session.note = note && note.trim() ? note.trim() : null
    return session
  }

  deleteSession(id: number) {
    const { day, session } = this.findSession(id)
    if (session.live) throw new MockProblem(409, "End the walk before deleting it.")
    const total = day.hours.reduce((a, h) => a + h.t, 0) || 1
    for (const h of day.hours) h.t = Math.round(h.t * (1 - session.steps / total))
    day.sessions = day.sessions.filter((s) => s.id !== id)
  }

  addManual(entry: { date: string; steps: number; note?: string | null }) {
    if (!(entry.steps > 0)) throw new MockProblem(400, "Steps must be more than zero.")
    if (entry.date > dayKey(new Date())) throw new MockProblem(400, "That day has not happened yet.")
    const created = { id: Math.floor(Math.random() * 1e9), date: entry.date, steps: Math.round(entry.steps), note: entry.note ?? null }
    this.day(entry.date).manual.push(created)
    return created
  }

  deleteManual(id: number) {
    for (const day of this.days.values()) {
      if (day.manual.some((m) => m.id === id)) {
        day.manual = day.manual.filter((m) => m.id !== id)
        return
      }
    }
    throw new MockProblem(404, "There is no such entry.")
  }

  stats() {
    const today = dayKey(new Date())
    const first = [...this.days.keys()].sort()[0] ?? today
    const from = first < addDaysToKey(today, -400) ? addDaysToKey(today, -400) : first
    const days = this.summaries(from, today)
    const sessions = [...this.days.values()].flatMap((d) => d.sessions)
    const hours = new Map([...this.days.values()].map((d) => [d.date, d.hours.map((h) => h.t)]))
    return computeStats(days, sessions, hours)
  }

  // ---- devices, settings, sources --------------------------------------------------------------------------

  devices() {
    const all = [...this.days.values()].flatMap((d) => d.sessions)
    return {
      saved: this.saved.map((s) => ({ ...this.profiles.freshSaved(s), sessions: all.filter((x) => x.deviceId === s.id).length, steps: all.filter((x) => x.deviceId === s.id).reduce((a, x) => a + x.steps, 0) })),
      found: this.found,
      scanning: this.scanning,
      drivers: DRIVERS,
      driversFolder: "~/Library/Application Support/Tread/Drivers",
    }
  }

  scan() {
    if (this.bluetooth !== "poweredOn") throw new MockProblem(409, "Bluetooth is not available, so nothing can be found.")
    this.scanning = true
    this.found = []
    this.later(1500, () => {
      this.found = [{ driverId: "urevo", driverName: DRIVERS[0].name, deviceId: "6C:4E:21:9A:0F:33", name: "CyberPad", rssi: -58, savedDeviceId: this.saved[0]?.id ?? null }]
    })
    this.later(4200, () => {
      this.found = [...this.found, { driverId: "simulator", driverName: DRIVERS[1].name, deviceId: "sim-1", name: "Simulated pad", rssi: null, savedDeviceId: null }]
    })
    this.later(12_000, () => (this.scanning = false))
  }

  updateDevice(id: number, change: { name?: string; autoConnect?: boolean }) {
    const device = this.saved.find((s) => s.id === id)
    if (!device) throw new MockProblem(404, "There is no such device.")
    if (change.name !== undefined) {
      if (!change.name.trim()) throw new MockProblem(400, "The name cannot be empty.")
      device.name = change.name.trim()
      if (this.connection.device?.id === id) this.connection = { ...this.connection, device: { ...this.connection.device, name: device.name } }
    }
    if (change.autoConnect !== undefined) device.autoConnect = change.autoConnect
    return device
  }

  forgetDevice(id: number) {
    if (this.connection.device?.id === id) this.disconnect()
    this.saved = this.saved.filter((s) => s.id !== id)
  }

  saveSettings(next: Settings) {
    if (!(next.dailyStepGoal >= 100)) throw new MockProblem(400, "The goal must be at least 100 steps.")
    // As the backend: left out, the break advice goes back to 60 minutes.
    const advisory = next.sessionAdvisoryMinutes ?? 60
    if (!(Number.isInteger(advisory) && advisory >= 0 && advisory <= 600)) throw new MockProblem(400, "sessionAdvisoryMinutes must be a whole number from 0 to 600.")
    next = { ...next, sessionAdvisoryMinutes: advisory }
    this.settings = next
    this.connection = { ...this.connection, autoConnect: next.autoConnect }
    return next
  }

  sources(): SourcesResponse {
    const last = this.batches[this.batches.length - 1]
    return {
      appleHealth: {
        hasData: this.batches.length > 0,
        lastImportAt: last?.importedAt ?? null,
        lastSampleAt: last?.to ? `${last.to}T21:14:00${toIso(new Date()).slice(19)}` : null,
        batches: this.batches,
        ingest: this.ingest.listening ? { url: "http://192.168.1.24:5742/api/ingest/v1/samples", token: this.ingest.token } : null,
        ingestPendingRestart: this.ingest.stored !== this.ingest.listening,
      },
    }
  }

  /** Receiving from the network, stored for the next start (the port opens or closes only then). */
  setIngest(enabled: unknown): SourcesResponse {
    if (typeof enabled !== "boolean") throw new MockProblem(400, "Send { enabled: true } or { enabled: false }.")
    this.ingest.stored = enabled
    return this.sources()
  }

  renewIngestToken(): SourcesResponse {
    const letters = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789"
    this.ingest.token = Array.from({ length: 24 }, () => letters[Math.floor(Math.random() * letters.length)]).join("")
    return this.sources()
  }

  importAppleHealth(fileName: string) {
    const today = dayKey(new Date())
    const batch: ImportBatch = {
      id: this.batches.length + 1,
      source: "apple-health",
      fileName,
      importedAt: toIso(new Date()),
      samples: 1_982,
      steps: 41_660,
      from: addDaysToKey(today, -6),
      to: today,
    }
    this.batches = [...this.batches, batch]
    return batch
  }

  deleteBatch(id: number) {
    if (this.trotImport?.batch.id === id) {
      removeTrotWalks(this.day(this.trotDay()), this.trotImport.walks)
      this.trotImport = null
      this.emit()
      return
    }
    if (!this.batches.some((b) => b.id === id)) throw new MockProblem(404, "There is no such import.")
    this.batches = this.batches.filter((b) => b.id !== id)
  }

  // ---- Trot ------------------------------------------------------------------------------------------------

  /** The evening of Trot's walks: a week ago. */
  private trotDay() {
    return addDaysToKey(dayKey(new Date()), -7)
  }

  trotStatus(): TrotStatus {
    const detected = this.trot !== "none"
    const running = this.trot === "running"
    const day = this.trotDay()
    return {
      detected,
      running,
      connected: running,
      version: running ? "0.9.4" : null,
      importable: detected ? { sessions: 10, days: 1, steps: TROT_STEPS, from: day, to: day } : null,
      lastImport: this.trotImport?.batch ?? null,
    }
  }

  /** Imports Trot's walks; again, it adds nothing (they are all in) and answers the same batch. */
  importTrot(at = new Date()): ImportBatch {
    if (this.trot === "none") throw new MockProblem(404, "No Trot database was found on this Mac.")
    if (this.trotImport) return this.trotImport.batch
    const day = this.trotDay()
    const walks = addTrotWalks(this.day(day))
    const minutes = walks.reduce((a, w) => a + w.activeSeconds / 60, 0)
    const batch: ImportBatch = {
      id: 9001,
      source: "treadmill",
      fileName: "trot.db",
      importedAt: toIso(at),
      // Steps, distance, energy and time for each minute.
      samples: minutes * 4,
      steps: TROT_STEPS,
      from: day,
      to: day,
    }
    this.trotImport = { batch, walks }
    this.emit()
    return batch
  }

  // ---- scripts and widgets ---------------------------------------------------------------------------------

  todayV1(): TodayV1 {
    const state = this.state()
    const t = state.today
    const connected = state.connection.phase === "connected"
    return {
      date: t.date,
      timezone: Intl.DateTimeFormat().resolvedOptions().timeZone,
      steps: t.steps,
      goal: t.goal,
      goalMet: t.goalMet,
      walkingSeconds: t.walkingSeconds,
      activeSeconds: t.activeSeconds,
      distanceKm: t.distanceKm,
      energyKcal: t.energyKcal,
      sessions: t.sessions,
      asOf: state.now,
      live: {
        connected,
        state: state.telemetry?.state ?? null,
        speedKmh: state.telemetry?.speedKmh ?? null,
        lastReadingAt: state.connection.lastReadingAt,
        stale: state.connection.stale,
      },
    }
  }

  /** For trying the views by hand from the console: a walk of `minutes` today, as if it had just ended. */
  addFinishedWalk(minutes: number, kmh: number) {
    const now = new Date()
    addSession(this.day(dayKey(now)), Math.max(0, now.getHours() * 60 + now.getMinutes() - minutes), minutes, kmh, false)
    this.emit()
  }
}

const round1 = (v: number) => Math.round(v * 10) / 10
