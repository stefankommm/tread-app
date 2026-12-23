/**
 * The sounds of what the treadmill and the day do: derived by comparing each live state with the one before, and
 * played only by the main window (its stream never pauses; the popover's does while hidden), also while the window
 * is hidden. One event, one sound, one page.
 *
 * Two rules shape most of it. The baseline: a first state, a state after a long gap, after the app was unreachable
 * or right after the page opened says nothing; only changes seen as they happen do. And the pad speaks for its own
 * events while Tread answers its own commands: with "My treadmill beeps" on, Tread voices the belt only when it
 * sent the command (a claim, in either page); with the pad muted, Tread becomes its voice.
 */
import type { AppState, BeltState, LiveSession, Stats } from "@/lib/api-types"
import type { Units } from "@/lib/format"
import type { Link, LiveState } from "@/lib/live-state"

import { isWhole } from "./cues"
import { speedDegree, type SoundName, type SoundParams } from "./palette"
import type { ClaimCommand } from "./policy"
import type { Handle, Step } from "./sound"

export interface StateCueDeps {
  play(name: SoundName, options?: { params?: SoundParams; gainDb?: number }): void
  run(steps: Step[]): Handle
  now(): number
  setTimeout(fn: () => void, ms: number): unknown
  clearTimeout(timer: unknown): void
  padBeeps(): boolean
  claimed(command: ClaimCommand, ms: number): boolean
  /** Small keys that must outlive a reload (goal and best once per day, saved once per walk). */
  load(key: string): string | null
  store(key: string, value: string): void
  units(): Units
  keepAwake(on: boolean): void
  /** A recorded walk ended and was kept: the page's quiet notice. Decided here, with its sound, so the two agree. */
  walkSaved(walk: LiveSession): void
}

const STALE_AFTER_MS = 20_000
const PAGE_SETTLE_MS = 1500
const LOST_DELAY_MS = 3000
const PAUSE_HOLD_MS = 800
const SAVED_DELAY_MS = 600
// The spec's 400 ms is shorter than the telemetry's 1 s beat, and a belt walks to a new speed in 0.5 km/h steps over
// a second or two: waiting past a beat gives one sound for the change, at the speed it settled on.
const HANDSET_SPEED_SETTLE_MS = 1200
// The belt climbing to its start speed right after it starts is part of the start, not a handset change.
const START_RAMP_MS = 5000
const START_AFTER_COUNT_MS = 250
const RECENT_BELT_MS = 30_000
const BLIP_MS = 10_000
const GOAL_KEY = "tread-sound-goal"
const BEST_KEY = "tread-sound-best"
const SAVED_KEY = "tread-sound-saved"

interface Seen {
  app: AppState
  link: Link
  at: number
}

const beltOf = (app: AppState): BeltState => (app.connection.phase === "connected" ? (app.telemetry?.state ?? "unknown") : "unknown")

/** The state-to-sound rules, with the clock, timers, storage and output passed in (the tests drive it directly). */
export class StateCues {
  private deps: StateCueDeps
  private startedAt: number
  private prev: Seen | null = null
  private stats: Stats | null = null
  private best: { date: string; before: number | null } | null = null

  private counts: { handle: Handle; total: number; t0: number } | null = null
  private countedThisEpisode = false
  private beltMovedAt = -Infinity
  private runningSince = -Infinity
  /** When the link last left "connected". */
  private connectedBefore = -Infinity
  private lostPlayed = false
  private lostTimer: unknown = null
  private pauseTimer: unknown = null
  private startTimer: unknown = null
  private speedTimer: unknown = null
  private savedTimer: unknown = null
  private goalAt = -Infinity
  private goalChangedAt = -Infinity
  private outage = false

  constructor(deps: StateCueDeps) {
    this.deps = deps
    this.startedAt = deps.now()
  }

  setStats(stats: Stats | null) {
    this.stats = stats
  }

  private heardAt = -Infinity
  /**
   * An answer from the app: a state, or the stream's heartbeat (every 15 s). A quiet stream publishes no states, so
   * without this a state that changes after a quiet minute (steps added by hand, the goal they reach) would look
   * stale and be taken as a baseline. While answers keep coming the last state stays current; after a gap (the Mac
   * slept, the page was frozen) it does not, and the next state is a baseline.
   */
  heard(at: number) {
    if (this.prev && at - this.heardAt <= STALE_AFTER_MS) this.prev.at = Math.max(this.prev.at, at)
    this.heardAt = at
  }

  /** Feeds the next live state. */
  feed(live: Pick<LiveState, "app" | "link">) {
    const d = this.deps
    const now = d.now()
    const app = live.app
    if (!app) return
    const prev = this.prev
    this.prev = { app, link: live.link, at: now }

    const belt = beltOf(app)
    if (belt === "running" && (!prev || beltOf(prev.app) !== "running")) this.runningSince = now
    d.keepAwake(belt === "starting" || belt === "running")
    if (belt === "starting" || belt === "running" || belt === "paused") this.beltMovedAt = now
    if (live.link === "live" || live.link === "polling") this.outage = false

    const baseline =
      !prev ||
      now - prev.at > STALE_AFTER_MS ||
      prev.link === "connecting" ||
      prev.link === "unreachable" ||
      prev.link === "noAccess" ||
      now - this.startedAt < PAGE_SETTLE_MS
    if (prev && prev.app.today.goal !== app.today.goal) this.goalChangedAt = now
    if (baseline || !prev) {
      if (belt !== "starting") this.endCounts()
      return
    }

    this.link(prev, live.link, app)
    this.connection(prev.app, app, now)
    this.belt(prev.app, app, now)
    this.day(prev.app, app, now)
    this.session(prev.app, app, now)
  }

  // ---- the app unreachable --------------------------------------------------------------------------------------

  private link(prev: Seen, link: Link, app: AppState) {
    if (link !== "unreachable" || prev.link === "unreachable" || this.outage) return
    this.outage = true
    if (app.session) this.deps.play("lost")
  }

  // ---- connection -------------------------------------------------------------------------------------------------

  private connection(prev: AppState, app: AppState, now: number) {
    const d = this.deps
    const from = prev.connection.phase
    const to = app.connection.phase

    if (to === "connected" && (from === "scanning" || from === "connecting" || from === "reconnecting")) {
      d.clearTimeout(this.lostTimer)
      // A reconnect within seconds with no "lost" heard was a blip: nothing to announce.
      const blip = now - this.connectedBefore < BLIP_MS && !this.lostPlayed
      if (!blip) d.play("link.up")
      this.lostPlayed = false
    }
    if (from === "connected" && to !== "connected") this.connectedBefore = now
    if (from === "connected" && to === "reconnecting") {
      // Switching the pad off at the end of the day is not a failure; dropping out mid-walk is.
      const walking = !!app.session || now - this.beltMovedAt < RECENT_BELT_MS
      if (walking) {
        d.clearTimeout(this.lostTimer)
        this.lostTimer = d.setTimeout(() => {
          if (this.prev?.app.connection.phase === "connected") return
          this.lostPlayed = true
          d.play("lost")
        }, LOST_DELAY_MS)
      }
    }
    if (prev.bluetooth === "poweredOn" && (app.bluetooth === "poweredOff" || app.bluetooth === "unauthorized") && app.session) d.play("lost")
    if ((from === "scanning" || from === "connecting") && to === "disconnected" && app.connection.problem && d.claimed("connect", 30_000)) d.play("nope")
  }

  // ---- the belt ---------------------------------------------------------------------------------------------------

  private belt(prev: AppState, app: AppState, now: number) {
    const d = this.deps
    const from = beltOf(prev)
    const to = beltOf(app)

    if (to === "starting") {
      const n = app.telemetry?.countdownSeconds ?? null
      if (!d.padBeeps() && n !== null && n >= 1 && n <= 5) {
        if (!this.countedThisEpisode) {
          this.countedThisEpisode = true
          this.scheduleCounts(n, now)
        } else if (this.counts) {
          // The pad's own clock wins: when its number and ours drift apart by more than 400 ms, recount from here.
          const due = this.counts.t0 + (this.counts.total - n) * 1000
          if (Math.abs(due - now) > 400) {
            this.counts.handle.cancel()
            this.scheduleCounts(n, now)
          }
        }
      }
    } else {
      this.endCounts()
    }

    if (to === "running" && from !== "running" && from !== "unknown" && (!d.padBeeps() || d.claimed("start", 15_000))) {
      const lastCount = this.counts?.handle.lastOnset ?? null
      const wait = lastCount === null ? 0 : Math.max(0, lastCount + START_AFTER_COUNT_MS - now)
      // Waiting for the last count to ring out: a belt that stopped again meanwhile did not start after all.
      if (wait > 0)
        this.startTimer = d.setTimeout(() => {
          if (this.prev && beltOf(this.prev.app) === "running") d.play("start")
        }, wait)
      else d.play("start")
    }
    if (to !== "running") d.clearTimeout(this.startTimer)

    if (from === "running" && to === "paused" && !d.padBeeps() && !d.claimed("pause", 5000) && !d.claimed("end", 5000)) {
      d.clearTimeout(this.pauseTimer)
      // Telemetry can flicker: the pause counts once it has held for 800 ms.
      this.pauseTimer = d.setTimeout(() => {
        if (this.prev && beltOf(this.prev.app) === "paused") d.play("pause")
      }, PAUSE_HOLD_MS)
    }

    // The handset changed the speed (Tread's own changes were heard at the press): the final speed, once it settles.
    const caps = app.connection.device?.capabilities
    const was = prev.telemetry?.speedKmh ?? 0
    const is = app.telemetry?.speedKmh ?? 0
    const settled = now - this.runningSince > START_RAMP_MS
    if (from === "running" && to === "running" && settled && caps && Math.abs(is - was) >= caps.speedStepKmh - 1e-6 && !d.padBeeps() && !d.claimed("speed", 4000)) {
      d.clearTimeout(this.speedTimer)
      this.speedTimer = d.setTimeout(() => {
        const final = this.prev?.app.telemetry?.speedKmh ?? is
        const degree = speedDegree(final, caps.minSpeedKmh, caps.maxSpeedKmh)
        d.play("speed", { params: { degree, direction: final > was ? 1 : final < was ? -1 : 0, detent: isWhole(final, d.units()) }, gainDb: -6 })
      }, HANDSET_SPEED_SETTLE_MS)
    }
  }

  private scheduleCounts(n: number, now: number) {
    const steps: Step[] = Array.from({ length: n }, (_, i) => ({ name: "count", at: i * 1000 }))
    this.counts = { handle: this.deps.run(steps), total: n, t0: now }
  }

  /** Leaving "starting" stops every count that has not sounded yet. */
  private endCounts() {
    this.countedThisEpisode = false
    this.counts?.handle.cancel()
  }

  // ---- the day ----------------------------------------------------------------------------------------------------

  private day(prev: AppState, app: AppState, now: number) {
    const d = this.deps
    const date = app.today.date
    if (prev.today.date !== date) return

    if (this.best?.date !== date && this.stats) {
      const s = this.stats
      const eligible = s.lifetime.daysActive >= 14 && s.bestDay !== null && s.bestDay.date !== date && s.bestDay.steps >= 1000
      this.best = { date, before: eligible ? s.bestDay!.steps : null }
    }

    // Only a goal reached by walking (or adding steps), not one lowered past today's steps.
    const reached =
      !prev.today.goalMet && app.today.goalMet && prev.today.goal === app.today.goal && now - this.goalChangedAt > 10_000 && d.load(GOAL_KEY) !== date
    const before = this.best?.date === date ? this.best.before : null
    const isBest = (s: AppState) => before !== null && s.today.steps > before && s.today.goalMet
    const best = before !== null && !isBest(prev) && isBest(app) && d.load(BEST_KEY) !== date

    if (best) {
      d.store(BEST_KEY, date)
      if (reached) d.store(GOAL_KEY, date)
      // A best day right after the goal chime is marked, not chimed again.
      if (reached || now - this.goalAt >= 60_000) this.moment("goal.best", now)
    } else if (reached) {
      d.store(GOAL_KEY, date)
      this.moment("goal", now)
    }
  }

  private moment(name: "goal" | "goal.best", now: number) {
    this.deps.clearTimeout(this.savedTimer)
    this.goalAt = now
    this.deps.play(name)
  }

  // ---- the walk ---------------------------------------------------------------------------------------------------

  private session(prev: AppState, app: AppState, now: number) {
    const d = this.deps
    const was = prev.session
    if (!was || app.session?.id === was.id) return
    if (was.activeSeconds >= 60) {
      if (d.load(SAVED_KEY) === String(was.id)) return
      d.store(SAVED_KEY, String(was.id))
      d.walkSaved(was)
      // The goal's chime, heard just now, stands for the moment: no saved sound on top (the notice still shows).
      if (now - this.goalAt < 2000) return
      this.savedTimer = d.setTimeout(() => d.play("saved"), SAVED_DELAY_MS)
    } else if (d.claimed("end", 10_000)) {
      // Too short to keep as a walk: just the belt settling.
      d.play("pause")
    }
  }
}
