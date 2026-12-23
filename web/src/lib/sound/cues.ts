/**
 * The sounds of what the user does, as the views ask for them: one helper per kind of action, so a key and a click
 * that do the same thing sound the same, and a key that changes nothing gets the soft `bump`. These play at once in
 * the page that took the input (origin "user"). The belt and connection commands also leave a claim, so the main
 * window, which voices the treadmill's state, knows the change answered Tread and not the handset.
 */
import type { Capabilities } from "@/lib/api-types"
import type { Units } from "@/lib/format"

import { speedDegree, speedRun } from "./palette"
import { claim } from "./policy"
import { keyRepeating, sound, type Step } from "./sound"

export type Command = "connect" | "disconnect" | "start" | "pause" | "end" | "scan"

export type SpeedChange =
  /** − / +, ↑ / ↓. */
  | "nudge"
  /** The slider moving under the pointer (not yet sent). */
  | "drag"
  /** The slider let go. */
  | "commit"
  /** A preset: a short run up or down the ladder. */
  | "preset"

const KM_PER_MILE = 1.609344
const RUN_STEP_MS = 30

// The last speed sound's degree, and the last degree a slider drag named (a commit right after it stays quiet).
let lastDegree: number | null = null
let lastDrag: { degree: number; at: number } | null = null
// When bump was last asked for: a key held against an edge knocks once, not ~7 times a second.
let lastBumpAsk = -Infinity
const BUMP_HELD_MS = 500

/** A whole number in the unit shown, at the precision shown (one decimal): the slider's detents. */
export function isWhole(kmh: number, units: Units): boolean {
  const shown = Math.round((units === "imperial" ? kmh / KM_PER_MILE : kmh) * 10) / 10
  return Math.abs(shown - Math.round(shown)) < 1e-9
}

export const cue = {
  /** A key that could change nothing (already there, at the edge, not now). */
  bump() {
    const now = performance.now()
    const held = keyRepeating() && now - lastBumpAsk < BUMP_HELD_MS
    lastBumpAsk = now
    if (!held) sound.play("bump")
  },

  /** Views 1–5: each has its note; the pan leans toward where it lies. */
  view: (to: number, from: number) => sound.play("view", { params: { view: to, viewDirection: to > from ? 1 : to < from ? -1 : 0 } }),

  /** The calendar's cursor or open day moved: a page turn when the period on screen changed, else a tick, lit when
   * the day it landed on met its goal. */
  land: ({ forward, periodChanged, goalMet }: { forward: boolean; periodChanged: boolean; goalMet: boolean }) =>
    sound.play(periodChanged ? (forward ? "turn.next" : "turn.prev") : goalMet ? "tick.lit" : "tick"),

  /** A period page: forward is later in time. */
  turn: (forward: boolean) => sound.play(forward ? "turn.next" : "turn.prev"),
  /** Month → Week leans in, Week → Month leans back. */
  zoom: (to: "month" | "week") => sound.play(to === "week" ? "zoom.in" : "zoom.out"),
  home: () => sound.play("home"),
  /** Something opened (a day's panel, a switch on) or closed. */
  toggle: (on: boolean) => sound.play(on ? "toggle.on" : "toggle.off"),
  /** A small choice made (a segmented control, a copy). */
  tick: () => sound.play("tick"),
  /** Saved, noted. */
  done: () => sound.play("done"),

  /** A belt or connection command sent from this page. */
  command(command: Command) {
    if (command === "scan") return sound.play("tick")
    if (command === "start") sound.play("arm")
    else if (command === "pause") sound.play("pause")
    else if (command === "connect") sound.play("tick")
    else if (command === "disconnect") sound.play("link.down")
    claim(command)
  },

  /**
   * A speed asked for: the ladder note of the target (higher is faster), pulled from a semitone below or above.
   * `startMode` (the belt still, setting the next walk's start speed) plays 4 dB softer and claims nothing.
   */
  speed(
    target: number,
    from: number | null,
    caps: Pick<Capabilities, "minSpeedKmh" | "maxSpeedKmh">,
    units: Units,
    { change, startMode = false }: { change: SpeedChange; startMode?: boolean },
  ) {
    const degree = speedDegree(target, caps.minSpeedKmh, caps.maxSpeedKmh)
    const direction = from === null || Math.abs(target - from) < 1e-6 ? 0 : target > from ? 1 : -1
    const detent = isWhole(target, units)
    const base = startMode ? -4 : 0
    const now = performance.now()

    if (change === "drag") {
      // Nothing inside a degree: the slider speaks only when the note would change.
      if (lastDrag?.degree === degree) return
      lastDrag = { degree, at: now }
      lastDegree = degree
      sound.play("speed", { params: { degree, direction }, gainDb: base - 8 })
      return
    }
    if (!startMode) claim("speed")
    if (change === "commit" && lastDrag?.degree === degree && now - lastDrag.at < 150) return
    lastDrag = null

    const fromDegree = from === null ? degree : speedDegree(from, caps.minSpeedKmh, caps.maxSpeedKmh)
    const run = change === "preset" ? speedRun(fromDegree, degree) : []
    if (run.length > 1) {
      const steps: Step[] = run.map((d, i) => ({
        name: "speed",
        at: i * RUN_STEP_MS,
        params: { degree: d, direction, detent: i === run.length - 1 && detent },
        gainDb: base + (i === run.length - 1 ? 0 : -6),
      }))
      sound.run(steps)
    } else {
      const same = degree === lastDegree && !detent
      sound.play("speed", { params: { degree, direction, detent }, gainDb: base + (same ? -3 : 0) })
    }
    lastDegree = degree
  },
}
