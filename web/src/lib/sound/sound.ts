/**
 * Tread's sounds: the one entry point the views use. `sound.play(name)` is synchronous, fire-and-forget, and never
 * throws: it asks the policy (level, gaps, repeats), picks the recipe in the chosen character and hands it to the
 * engine. While sounds are off it returns before any audio work, and the AudioContext is not even created.
 *
 *   sound.play("tick")
 *   sound.play("speed", { params: { degree: 7, direction: 1, detent: true } })
 *   const counts = sound.run([{ name: "count", at: 0 }, { name: "count", at: 1000 }], "state")
 */
import { useSyncExternalStore } from "react"

import { Engine, reportOnce, type Scheduled } from "./engine"
import { recipeFor, soundInfo, type SoundName, type SoundParams } from "./palette"
import { firstAcrossPages, Gate, Variator, type Conditions, type Origin } from "./policy"
import { onSoundSettings, soundSettings, volumeDb } from "./settings"
import { createWaker, type Waker } from "./wake"

export interface PlayOptions {
  /** "user": this page's input, "state": the main window voicing the app's state, "preview": the sound check. */
  origin?: Origin
  params?: SoundParams
  gainDb?: number
}

export interface Step extends PlayOptions {
  name: SoundName
  /** ms after the first step. */
  at: number
}

/** A sequence on its way: cancel() stops what has not sounded yet. */
export interface Handle {
  cancel(): void
  /** Date.now() of the last step's onset, once scheduled. */
  lastOnset: number | null
}

/** What was let through, newest last; the dev hook and the browser tests read it. */
export interface PlayLog {
  name: SoundName
  origin: Origin
  at: number
  params?: SoundParams
}

const engine = new Engine()
const gate = new Gate()
const variator = new Variator(Math.random)
const log: PlayLog[] = []
// A failure heard in one page is not heard again from the other within this long.
const NOPE_ACROSS_PAGES_MS = 2000
// Handles cancelled before the engine got to schedule them.
const cancelled = new WeakSet<Handle>()
// When the context is made and woken, and whether a sound may play yet (wake.ts); set by installSound.
let waker: Waker | null = null

// ---- calls (the host sends "tread:mic" { active } once it can tell) -----------------------------------------------

let call = { known: false, active: false }
const callListeners = new Set<() => void>()

function conditions(): Conditions {
  const s = soundSettings()
  return { level: s.level, hidden: document.visibilityState === "hidden", callQuiet: call.active && s.quietInCalls }
}

/** Whether the host reports the microphone, and whether it is in use. */
export function useCallState() {
  return useSyncExternalStore(
    (listener) => {
      callListeners.add(listener)
      return () => callListeners.delete(listener)
    },
    () => call,
  )
}

// ---- playing --------------------------------------------------------------------------------------------------------

function waitFor(name: SoundName, origin: Origin): number {
  // A key's answer that comes late is worse than none; the belt and the goal may wait for the device to wake.
  const tier = soundInfo(name).tier
  if (origin === "preview" || (tier !== "touch" && tier !== "answer")) return 2000
  // The very first key press creates the context, and the output device's first start can take longer than a later
  // resume: that press may wait a little more, so the first W after launch is heard too.
  return performance.now() - engine.createdAt < 1000 ? 400 : 150
}

function schedule(steps: Step[], origin: Origin, handle: Handle) {
  const character = soundSettings().character
  const items = steps.map((s) => ({
    name: s.name,
    recipe: recipeFor(s.name, s.params, character),
    gainDb: s.gainDb ?? 0,
    variation: variator.draw(s.name, soundInfo(s.name).tier),
    at: s.at / 1000,
  }))
  void engine.ready(waitFor(steps[0].name, origin)).then((ok) => {
    try {
      if (!ok || cancelled.has(handle)) return
      const scheduled: Scheduled | null = engine.schedule(items)
      if (!scheduled) return
      const ctx = engine.context!
      handle.lastOnset = Date.now() + (scheduled.lastOnset - ctx.currentTime) * 1000
      handle.cancel = () => scheduled.cancel()
    } catch (error) {
      reportOnce(error)
    }
  }, reportOnce)
}

/**
 * Plays a sequence on the audio clock (counts, a speed run, the sound check's walk). The policy judges it as one
 * play of its first step; each step keeps its own gain.
 */
function run(steps: Step[], origin: Origin = "user"): Handle {
  const handle: Handle = { lastOnset: null, cancel: () => cancelled.add(handle) }
  try {
    if (steps.length === 0) return handle
    const first = steps[0]
    const s = soundSettings()
    if (origin !== "preview" && s.level === "off") return handle
    // Nothing sounds as the page opens: whatever was asked before it settled (and before any press) is not owed.
    if (waker && !waker.mayPlay(origin)) return handle
    const info = soundInfo(first.name)
    const verdict = gate.check({ name: first.name, origin, tier: info.tier, essential: info.essential }, conditions(), performance.now())
    if (!verdict.play) {
      if (verdict.trailing !== undefined) gate.defer(first.name, steps, verdict.trailing, (fn, ms) => setTimeout(fn, ms), (latest) => run(latest as Step[], origin))
      return handle
    }
    if (first.name === "nope" && origin !== "preview" && !firstAcrossPages("nope", NOPE_ACROSS_PAGES_MS)) return handle
    const now = performance.now()
    for (const step of steps) log.push({ name: step.name, origin, at: now + step.at, params: step.params })
    if (log.length > 200) log.splice(0, log.length - 200)
    schedule(
      steps.map((step) => ({ ...step, gainDb: (step.gainDb ?? 0) + verdict.gainDb })),
      origin,
      handle,
    )
  } catch (error) {
    reportOnce(error)
  }
  return handle
}

export const sound = {
  play(name: SoundName, { origin = "user", params, gainDb }: PlayOptions = {}): void {
    run([{ name, params, gainDb, at: 0 }], origin)
  },
  run,
  /** Creates and wakes the engine from a user gesture, whatever the level (the sound check opening). */
  unlock() {
    try {
      engine.create()
      engine.resume()
    } catch (error) {
      reportOnce(error)
    }
  },
  /** Stops everything sounding, with a 50 ms fade. */
  hush() {
    try {
      engine.hush()
    } catch (error) {
      reportOnce(error)
    }
  },
  /** The belt is starting or moving: keep the audio device awake for the counts and the start. */
  keepAwake(on: boolean) {
    engine.keepAwake = on
  },
  /** For the sound check: the engine's state, rate and output latency, or null before the first sound. */
  status(): { state: string; sampleRate: number; latencyMs: number } | null {
    const ctx = engine.context
    if (!ctx) return null
    return { state: ctx.state, sampleRate: ctx.sampleRate, latencyMs: Math.round((ctx.baseLatency + (ctx.outputLatency || 0)) * 1000) }
  },
  /** The sound check's meter: on while it is open. level() is the RMS of the last 50 ms, 0..1. */
  meter(on: boolean) {
    engine.setMeter(on)
  },
  level: () => engine.level(),
  log: log as readonly PlayLog[],
}

// ---- held keys ----------------------------------------------------------------------------------------------------

// Whether the key press being handled is the keyboard's auto-repeat: set by installSound's listener, which runs
// before the app's handlers (capture phase on window).
let keyRepeat = false

/** True while the key press being handled is an auto-repeat of a held key. */
export function keyRepeating(): boolean {
  return keyRepeat
}

// ---- lifecycle ------------------------------------------------------------------------------------------------------

/**
 * Wires the engine to the page, from main.tsx in both views. In Tread's own shell (`shell`: the window, the menu bar
 * view) the context is made at load, since the host lets audio start without a click; in a plain browser the first
 * key or click creates it (WebKit starts one only after a gesture). Every later press resumes it if needed, and a
 * page (or the popover) coming back into view resumes it too. Escape is not a user activation, so it never creates
 * one. Sounds Off: no context at all. See wake.ts.
 */
export function installSound({ shell = false }: { shell?: boolean } = {}) {
  waker = createWaker(engine, { shell, level: () => soundSettings().level, now: () => performance.now(), report: reportOnce })
  const w = waker
  const unlock = (event: Event) => w.press(event instanceof KeyboardEvent ? event : null)
  window.addEventListener("pointerdown", unlock, true)
  window.addEventListener("keydown", unlock, true)
  window.addEventListener("keydown", (event) => (keyRepeat = event.repeat), true)
  window.addEventListener("keyup", () => (keyRepeat = false), true)
  window.addEventListener("pointerdown", () => (keyRepeat = false), true)
  document.addEventListener("visibilitychange", () => {
    if (document.visibilityState === "visible") w.shown()
  })
  // The menu bar view: WebKit keeps a hidden popover's context suspended; shown, it may run again.
  window.addEventListener("tread:popover", (event) => {
    if ((event as CustomEvent<{ visible?: boolean }>).detail?.visible !== false) w.shown()
  })
  window.addEventListener("pagehide", () => engine.close())

  const apply = () => {
    const s = soundSettings()
    engine.setMasterDb(volumeDb(s.volume))
    // Off means off: the context goes, and with it any hold on the audio device. A preview brings it back. On again
    // in the shell, it is made again at once.
    w.settings()
  }
  apply()
  onSoundSettings(apply)
  // In the shell, make and start the context now: nothing plays (see mayPlay), it is only ready when a walk starts.
  w.load()

  window.addEventListener("tread:mic", (event) => {
    call = { known: true, active: (event as CustomEvent<{ active?: boolean }>).detail?.active === true }
    for (const listener of callListeners) listener()
  })

  if (import.meta.env.DEV) {
    // The browser tests' window into the engine: what was let through, and offline metrics of every sound.
    Object.assign(window, {
      __treadSound: {
        lastPlays: log,
        status: sound.status,
        mayPlay: (origin: "user" | "state" | "preview" = "state") => w.mayPlay(origin),
        report: async () => (await import("./report")).report(),
      },
    })
  }
}
