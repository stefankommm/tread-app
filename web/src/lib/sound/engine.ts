/**
 * The page's one AudioContext and what hangs off it: a bus per tier, the master (volume) into a safety limiter, the
 * voice cap, chokes, ducking under the big moments, the idle suspend and WebKit's quirks. It plays recipes; what
 * plays and when is decided in sound.ts.
 *
 * WebKit starts an AudioContext suspended until a user gesture (the host lifts that rule where it can), may report
 * "interrupted", and now and then runs a context that is "running" but silent; each is handled here. Nothing in
 * this module throws: a failure is silence.
 */
import type { Recipe, SoundName, Tier } from "./palette"
import type { Variation } from "./policy"
import { addLimiter, db, LIMITER_MAKEUP_DB, noiseBuffer, renderSound, type Instance } from "./render"

export interface ScheduleItem {
  name: SoundName
  recipe: Recipe
  gainDb: number
  variation: Variation
  /** Seconds after the batch's start. */
  at: number
}

/** A scheduled batch: cancel() stops whatever of it has not finished. */
export interface Scheduled {
  cancel(): void
  /** Context time of the batch's first and last onsets. */
  startsAt: number
  lastOnset: number
}

interface Playing {
  name: SoundName
  tier: Tier
  instance: Instance
}

const TIERS: Tier[] = ["touch", "answer", "belt", "moment", "hero"]
const MAX_PLAYING = 6
// A new one of these fades the previous one still sounding (8 ms): a run of ticks is a run, not a smear.
const CHOKE_FAMILY: Partial<Record<SoundName, string>> = {
  tick: "tick",
  "tick.lit": "tick",
  "turn.next": "turn",
  "turn.prev": "turn",
  "zoom.in": "zoom",
  "zoom.out": "zoom",
  speed: "speed",
  view: "view",
}
const IDLE_SUSPEND_MS = 30_000
const WATCHDOG_MS = 250
const REBUILD_AT_MOST_EVERY_MS = 60_000

const reported = new Set<string>()
/** Logs a failure once per message, quietly: sound is never worth a console full of errors. */
export function reportOnce(error: unknown) {
  const message = error instanceof Error ? error.message : String(error)
  if (reported.has(message)) return
  reported.add(message)
  console.debug("[sound]", message)
}

export class Engine {
  private ctx: AudioContext | null = null
  private buses = new Map<Tier, GainNode>()
  private master: GainNode | null = null
  private limiter: DynamicsCompressorNode | null = null
  private analyser: AnalyserNode | null = null
  private noise: AudioBuffer | null = null
  private playing: Playing[] = []
  private idleTimer: ReturnType<typeof setTimeout> | undefined
  private lastRebuild = -Infinity
  private resumedAt = -Infinity
  private masterDb = 0
  private meterOn = false
  private awake = false
  /** performance.now() when the context was last created: its first start can take longer than a later resume. */
  createdAt = -Infinity

  /** While true (the belt is starting or moving) the context is never suspended: a count may come any moment. */
  get keepAwake(): boolean {
    return this.awake
  }
  set keepAwake(on: boolean) {
    // The belt has stopped: the idle suspend that was skipped while it moved gets its turn again.
    if (this.awake && !on) this.armIdle(0)
    this.awake = on
  }

  get context(): AudioContext | null {
    return this.ctx
  }

  /** The context, created on first need. Null where Web Audio is missing or refuses. */
  create(): AudioContext | null {
    if (this.ctx) return this.ctx
    try {
      const ctx = new AudioContext({ latencyHint: "interactive" })
      const limiter = addLimiter(ctx)
      const master = ctx.createGain()
      master.connect(limiter)
      limiter.connect(ctx.destination)
      for (const tier of TIERS) {
        const bus = ctx.createGain()
        bus.connect(master)
        this.buses.set(tier, bus)
      }
      this.ctx = ctx
      this.createdAt = performance.now()
      this.master = master
      this.limiter = limiter
      this.noise = noiseBuffer(ctx, Math.random)
      this.setMasterDb(this.masterDb)
      this.setMeter(this.meterOn)
      return ctx
    } catch (error) {
      reportOnce(error)
      return null
    }
  }

  get running(): boolean {
    return this.ctx?.state === "running"
  }

  /** Asks the context to run; "interrupted" (Safari) counts as suspended. */
  resume() {
    const ctx = this.ctx
    if (!ctx || ctx.state === "running" || ctx.state === "closed") return
    this.resumedAt = performance.now()
    ctx.resume().catch(reportOnce)
    // A resume with nothing to play (a key typed in a field, the page shown again) must not hold the audio device
    // awake for good: the idle suspend is armed here too, and pushed back by every sound scheduled after.
    this.armIdle(0)
  }

  /** Resolves true once the context runs, or false after `maxMs`: a sound that would come late is better dropped. */
  async ready(maxMs: number): Promise<boolean> {
    const ctx = this.create()
    if (!ctx) return false
    if (ctx.state === "running") return true
    this.resume()
    await Promise.race([ctx.resume().catch(reportOnce), new Promise((resolve) => setTimeout(resolve, maxMs))])
    // Read again: the await may have changed it.
    return this.ctx === ctx && (ctx.state as AudioContextState) === "running"
  }

  /** Master gain: the volume (dB) and the call trim, less the limiter's built-in make-up. */
  setMasterDb(value: number) {
    this.masterDb = value
    const master = this.master
    if (!master || !this.ctx) return
    const now = this.ctx.currentTime
    master.gain.cancelScheduledValues(now)
    master.gain.setValueAtTime(master.gain.value, now)
    master.gain.linearRampToValueAtTime(value === -Infinity ? 0 : db(value - LIMITER_MAKEUP_DB), now + 0.005)
  }

  /** Schedules a batch on the audio clock. Assumes the context runs (see ready()). */
  schedule(items: ScheduleItem[]): Scheduled | null {
    const ctx = this.ctx
    const noise = this.noise
    if (!ctx || !noise || ctx.state !== "running") return null
    // Right after a resume the output needs a moment longer before it is really moving.
    const lead = performance.now() - this.resumedAt < 500 ? 0.03 : 0.01
    const start = ctx.currentTime + lead
    this.prune()

    const families = new Set(items.map((i) => CHOKE_FAMILY[i.name]).filter(Boolean))
    for (const p of this.playing) if (families.has(CHOKE_FAMILY[p.name])) p.instance.stop(8)
    this.prune()

    const mine: Instance[] = []
    for (const item of items) {
      const when = start + item.at
      if (!this.makeRoom(item.recipe.tier, when)) continue
      const bus = this.buses.get(item.recipe.tier)!
      const instance = renderSound(ctx, bus, item.recipe, when, {
        gainDb: item.gainDb + item.variation.db,
        cents: item.variation.cents,
        bpScale: item.variation.bpScale,
        noise,
        noiseOffset: () => Math.random() * 0.9,
      })
      const playing: Playing = { name: item.name, tier: item.recipe.tier, instance }
      instance.onDone = () => (this.playing = this.playing.filter((p) => p !== playing))
      this.playing.push(playing)
      mine.push(instance)
      if (item.recipe.tier === "moment" || item.recipe.tier === "hero") this.duck(when, instance.endsAt)
    }
    this.armIdle(Math.max(start, ...mine.map((i) => i.endsAt)) - ctx.currentTime)
    this.watch(ctx)
    return {
      startsAt: start,
      lastOnset: start + Math.max(0, ...items.map((i) => i.at)),
      // Only what has not begun: a count already sounding keeps its tail.
      cancel: () => {
        for (const i of mine) if (i.startsAt > ctx.currentTime) i.stop(0)
      },
    }
  }

  private prune() {
    const now = this.ctx?.currentTime ?? 0
    this.playing = this.playing.filter((p) => p.instance.endsAt > now)
  }

  /**
   * The voice cap: at most six sounds at once. A seventh takes the oldest touch sound's place; a touch sound with
   * no room is dropped; otherwise the oldest that is not a moment or the goal gives way. Those are never cut.
   */
  private makeRoom(tier: Tier, when: number): boolean {
    // Only what sounds at that moment counts: a sequence's later notes are not yet anyone's rival.
    const sounding = this.playing.filter((p) => p.instance.startsAt <= when && p.instance.endsAt > when)
    if (sounding.length < MAX_PLAYING) return true
    const touch = sounding.find((p) => p.tier === "touch")
    const victim = touch ?? (tier === "touch" ? undefined : sounding.find((p) => p.tier !== "moment" && p.tier !== "hero"))
    if (!victim) return tier !== "touch"
    victim.instance.stop(10)
    this.playing = this.playing.filter((p) => p !== victim)
    return true
  }

  /** While a moment or the goal sounds, touch dips 9 dB and answers 6 dB, so the big one is heard whole. */
  private duck(from: number, endsAt: number) {
    // The audible body of these sounds is about the first 70% of their length (measured: goal 850 of 1226 ms).
    const until = from + (endsAt - from) * 0.7
    for (const [tier, depth] of [
      ["touch", -9],
      ["answer", -6],
    ] as const) {
      const g = this.buses.get(tier)!.gain
      g.cancelScheduledValues(from)
      g.setValueAtTime(1, from)
      g.linearRampToValueAtTime(db(depth), from + 0.02)
      g.setValueAtTime(db(depth), until)
      g.linearRampToValueAtTime(1, until + 0.2)
    }
  }

  /** Suspends the context after 30 s of quiet (it holds the audio device awake), unless the belt is busy. */
  private armIdle(busyFor: number) {
    clearTimeout(this.idleTimer)
    this.idleTimer = setTimeout(() => {
      if (!this.awake && this.ctx?.state === "running") this.ctx.suspend().catch(reportOnce)
    }, IDLE_SUSPEND_MS + Math.max(0, busyFor) * 1000)
  }

  /** WebKit sometimes reports "running" while the clock stands still: then the context is rebuilt (once a minute at most). */
  private watch(ctx: AudioContext) {
    const t0 = ctx.currentTime
    setTimeout(() => {
      if (this.ctx !== ctx || ctx.state !== "running" || ctx.currentTime - t0 >= 0.1) return
      if (performance.now() - this.lastRebuild < REBUILD_AT_MOST_EVERY_MS) return
      this.lastRebuild = performance.now()
      reportOnce(new Error("The audio clock stood still; the sound engine was restarted."))
      this.close()
      this.create()
    }, WATCHDOG_MS)
  }

  /** Fades everything out over 50 ms, then puts the master back: stops a sound check sequence. */
  hush() {
    const ctx = this.ctx
    if (!ctx || !this.master) return
    const now = ctx.currentTime
    for (const p of this.playing) p.instance.stop(50)
    this.playing = []
    const g = this.master.gain
    const level = g.value
    g.cancelScheduledValues(now)
    g.setValueAtTime(level, now)
    g.linearRampToValueAtTime(level * 0.001, now + 0.05)
    g.setValueAtTime(level, now + 0.07)
  }

  /** The level meter for the sound check: an analyser after the limiter while it is on. */
  setMeter(on: boolean) {
    this.meterOn = on
    const ctx = this.ctx
    if (!ctx || !this.limiter) return
    this.limiter.disconnect()
    if (on) {
      this.analyser ??= ctx.createAnalyser()
      this.analyser.fftSize = 2048
      this.limiter.connect(this.analyser).connect(ctx.destination)
    } else {
      this.analyser?.disconnect()
      this.analyser = null
      this.limiter.connect(ctx.destination)
    }
  }

  /** RMS of the last ~50 ms of output (0..1), or 0 without a meter. */
  level(): number {
    const a = this.analyser
    if (!a) return 0
    const n = Math.min(a.fftSize, Math.round((this.ctx?.sampleRate ?? 48000) * 0.05))
    const data = new Float32Array(a.fftSize)
    a.getFloatTimeDomainData(data)
    let e = 0
    for (let i = data.length - n; i < data.length; i++) e += data[i] * data[i]
    return Math.sqrt(e / n)
  }

  close() {
    const ctx = this.ctx
    this.ctx = null
    this.master = null
    this.limiter = null
    this.analyser = null
    this.noise = null
    this.buses.clear()
    this.playing = []
    clearTimeout(this.idleTimer)
    ctx?.close().catch(reportOnce)
  }
}
