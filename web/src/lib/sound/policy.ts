/**
 * When a sound may play and how loud: the level setting, the minimum gaps per sound, the trailing edge for speed,
 * faster-is-softer for repeats, the global ceiling, and the micro-variation that keeps the 500th tick from being
 * identical to the 499th. Pure, with the clock and timers passed in, so the tests drive it with a fake clock.
 */
import type { SoundName, Tier } from "./palette"
import type { SoundLevel } from "./settings"

export type Origin = "user" | "state" | "preview"

export interface Request {
  name: SoundName
  origin: Origin
  tier: Tier
  essential: boolean
}

export interface Conditions {
  level: SoundLevel
  /** The page is hidden: no one is at its keys, so touch sounds would only be noise. */
  hidden: boolean
  /** A call is on and "Quieter during calls" is set: essential sounds only, 6 dB lower. */
  callQuiet: boolean
}

export type Verdict = { play: true; gainDb: number } | { play: false; trailing?: number }

// Minimum ms between two starts of a sound; a request inside the gap is dropped (speed: kept for the trailing edge).
const GAP_MS: Partial<Record<SoundName, number>> = {
  tick: 40,
  "tick.lit": 40,
  speed: 50,
  "toggle.on": 60,
  "toggle.off": 60,
  "turn.next": 70,
  "turn.prev": 70,
  view: 70,
  "zoom.in": 80,
  "zoom.out": 80,
  bump: 150,
  home: 150,
  arm: 300,
  done: 300,
  nope: 1000,
  "link.down": 2000,
  start: 3000,
  "link.up": 10_000,
  lost: 30_000,
}
// Pause is the user's own (300 ms) or the treadmill's (3 s): kept apart so one never blocks the other.
const PAUSE_GAP_MS = { user: 300, state: 3000 } as const

const SOFTER_WITHIN_MS = 150
const SOFTER_STEP_DB = 1.5
const SOFTER_FLOOR_DB = -8
const SOFTER_RESET_MS = 300
const CEILING_PER_S = 12
const CALL_TRIM_DB = -6

export class Gate {
  private lastStart = new Map<string, number>()
  private softer = new Map<SoundName, { at: number; db: number }>()
  private starts: number[] = []
  private trailing = new Map<string, unknown>()

  /** Decides one request at time `now` (ms). */
  check(req: Request, when: Conditions, now: number): Verdict {
    if (req.origin === "preview") return { play: true, gainDb: 0 }
    if (when.level === "off") return { play: false }
    const essentialOnly = when.level === "essential" || when.callQuiet
    if (essentialOnly && !req.essential) return { play: false }
    if (when.hidden && req.tier === "touch") return { play: false }

    const key = req.name === "pause" ? `pause:${req.origin}` : req.name
    const gap = req.name === "pause" ? PAUSE_GAP_MS[req.origin] : (GAP_MS[req.name] ?? 0)
    const last = this.lastStart.get(key)
    if (last !== undefined && now - last < gap) return req.name === "speed" ? { play: false, trailing: last + gap - now } : { play: false }

    this.starts = this.starts.filter((t) => now - t < 1000)
    if (this.starts.length >= CEILING_PER_S && req.tier === "touch") return { play: false }

    this.lastStart.set(key, now)
    this.starts.push(now)
    return { play: true, gainDb: this.softerDb(req.name, now) + (when.callQuiet ? CALL_TRIM_DB : 0) }
  }

  /** Faster is softer: a repeat within 150 ms plays 1.5 dB under the one before, down to -8 dB. */
  private softerDb(name: SoundName, now: number): number {
    const prev = this.softer.get(name)
    let db = 0
    if (prev && now - prev.at < SOFTER_RESET_MS) db = now - prev.at < SOFTER_WITHIN_MS ? Math.max(SOFTER_FLOOR_DB, prev.db - SOFTER_STEP_DB) : prev.db
    this.softer.set(name, { at: now, db })
    return db
  }

  /**
   * Holds the latest request inside a trailing gap and plays it when the gap ends, so the last key of a burst
   * always sounds. `schedule` is setTimeout, or a fake one in tests.
   */
  defer(key: string, payload: unknown, inMs: number, schedule: (fn: () => void, ms: number) => void, fire: (payload: unknown) => void) {
    const waiting = this.trailing.has(key)
    this.trailing.set(key, payload)
    if (waiting) return
    schedule(() => {
      const latest = this.trailing.get(key)
      this.trailing.delete(key)
      fire(latest)
    }, inMs)
  }
}

export interface Variation {
  cents: number
  db: number
  bpScale: number
}

const NONE: Variation = { cents: 0, db: 0, bpScale: 1 }

/**
 * Micro-variation, production only. Touch sounds wander by up to 7 cents and 0.75 dB, so a run of ticks never
 * sounds like one sample looped; speed only in level (its pitch is data); everything rarer keeps its exact
 * signature so it is recognised.
 */
export class Variator {
  private last = new Map<SoundName, Variation>()
  private rng: () => number
  constructor(rng: () => number) {
    this.rng = rng
  }

  draw(name: SoundName, tier: Tier): Variation {
    if (tier !== "touch") return NONE
    const u = (span: number) => (this.rng() * 2 - 1) * span
    if (name === "speed") return { ...NONE, db: u(0.5) }
    const next = () => ({ cents: u(7), db: u(0.75), bpScale: 0.88 + this.rng() * 0.24 })
    let v = next()
    const prev = this.last.get(name)
    // Two plays that came out almost the same are the machine-gun effect variation is there to avoid.
    if (prev && Math.abs(v.cents - prev.cents) < 2 && Math.abs(v.db - prev.db) < 0.2) v = next()
    this.last.set(name, v)
    return v
  }
}

// ---- claims ------------------------------------------------------------------------------------------------------

/** The belt and connection commands either page can send. */
export type ClaimCommand = "start" | "pause" | "end" | "speed" | "connect" | "disconnect"

const CLAIM = "tread-sound-claim:"

/**
 * Marks a command as sent by Tread, in storage both pages share: the main window, which voices the treadmill's
 * state, then knows the change answered a click (in either page) and was not the handset.
 */
export function claim(command: ClaimCommand, now = Date.now()) {
  try {
    localStorage.setItem(CLAIM + command, String(now))
  } catch {
    // No storage: the main window then treats the change as the treadmill's own.
  }
}

/** True when `command` was claimed less than `ms` ago. */
export function claimed(command: ClaimCommand, ms: number, now = Date.now()): boolean {
  try {
    const at = Number(localStorage.getItem(CLAIM + command))
    return at > 0 && now - at < ms
  } catch {
    return false
  }
}

const HEARD = "tread-sound-heard:"

/**
 * True for the first page to ask within `ms`, in storage both pages share, and marks it heard. One failure is answered
 * once even when both pages learn of it: a connect started from the popover fails there as an error toast and in the
 * main window as a state change.
 */
export function firstAcrossPages(name: string, ms: number, now = Date.now()): boolean {
  try {
    const at = Number(localStorage.getItem(HEARD + name))
    if (at > 0 && now - at < ms) return false
    localStorage.setItem(HEARD + name, String(now))
  } catch {
    // No storage: each page answers for itself.
  }
  return true
}
