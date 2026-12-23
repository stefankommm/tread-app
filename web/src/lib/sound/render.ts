/**
 * Builds the Web Audio graph for one play of a recipe. Pure graph-building with no globals, so the same code plays
 * in the app (an AudioContext) and renders offline for the checks (an OfflineAudioContext, in a browser or in
 * node-web-audio-api).
 *
 * Only oscillators, biquads, gains and a stereo panner: the cheapest graph WebKit runs without surprises. Every
 * envelope is a linear attack, an exponential fall to -60 dB and a 6 ms linear ramp to zero, set with plain
 * setValueAtTime / ramps (WebKit and the reference renderer disagree on chained setTargetAtTime).
 */
import type { Recipe, Voice } from "./palette"

export interface RenderOptions {
  /** dB added on top of the recipe (faster-is-softer, a quieter variant). */
  gainDb?: number
  /** Micro-variation: pitch in cents, applied to every oscillator and glide. */
  cents?: number
  /** Micro-variation: contact band-pass centres are multiplied by this. */
  bpScale?: number
  /** The context's shared one-second white-noise buffer. */
  noise: AudioBuffer
  /** Where in the noise buffer a noise source starts, in seconds (0 in tests, random in use). */
  noiseOffset: () => number
}

export interface Instance {
  startsAt: number
  /** When the last envelope reaches zero, in the context's time. */
  endsAt: number
  /** Fades the whole sound to silence over `fadeMs` and stops it. */
  stop(fadeMs: number): void
  /** Called once every source has ended and the nodes are disconnected. */
  onDone?: () => void
}

export const db = (x: number) => Math.pow(10, x / 20)

const RELEASE = 0.006
const STOP_AFTER = 0.01

/** Sets the envelope on `param` and returns when its source may stop. */
function envelope(param: AudioParam, t0: number, peak: number, attack: number, hold: number, decay: number): number {
  param.setValueAtTime(0, t0)
  param.linearRampToValueAtTime(peak, t0 + attack)
  if (hold > 0) param.setValueAtTime(peak, t0 + attack + hold)
  param.exponentialRampToValueAtTime(peak * 0.001, t0 + attack + hold + decay)
  param.linearRampToValueAtTime(0, t0 + attack + hold + decay + RELEASE)
  return t0 + attack + hold + decay + STOP_AFTER
}

export function renderSound(ctx: BaseAudioContext, dest: AudioNode, recipe: Recipe, when: number, opts: RenderOptions): Instance {
  const nodes: AudioNode[] = []
  // Each source with the time it is set to stop, so a fade never lengthens one.
  const sources = new Map<AudioScheduledSourceNode, number>()
  const pitch = Math.pow(2, (opts.cents ?? 0) / 1200)
  const bpScale = opts.bpScale ?? 1

  const gain = (value: number) => {
    const g = ctx.createGain()
    g.gain.value = value
    nodes.push(g)
    return g
  }
  const noiseSource = (t0: number) => {
    const src = ctx.createBufferSource()
    src.buffer = opts.noise
    src.loop = true
    src.start(t0, opts.noiseOffset())
    nodes.push(src)
    return src
  }
  const oscillator = (type: OscillatorType, f: number, glideFrom: number | undefined, glideMs: number | undefined, t0: number) => {
    const osc = ctx.createOscillator()
    osc.type = type
    // The starting frequency is also the param's plain value. Without it WebKit's oscillators start with a phase
    // taken from the default 440 Hz, so a tone and its partials begin out of step: the same energy, peaks up to
    // 1.5 dB higher than the design (found by rendering the palette in WebKit and in node-web-audio-api).
    osc.frequency.value = (glideFrom !== undefined && glideMs ? glideFrom : f) * pitch
    if (glideFrom !== undefined && glideMs) {
      osc.frequency.setValueAtTime(glideFrom * pitch, t0)
      osc.frequency.exponentialRampToValueAtTime(f * pitch, t0 + glideMs / 1000)
    } else {
      osc.frequency.setValueAtTime(f * pitch, t0)
    }
    osc.start(t0)
    nodes.push(osc)
    return osc
  }
  const stopAt = (src: AudioScheduledSourceNode, at: number) => {
    src.stop(at)
    sources.set(src, at)
  }

  // The sound's own output: what a choke or the voice cap fades, and where the character's lowpass sits.
  const out = gain(1)
  let tail: AudioNode = out
  if (recipe.busLowpass) {
    const lp = ctx.createBiquadFilter()
    lp.type = "lowpass"
    lp.frequency.value = recipe.busLowpass
    lp.Q.value = -3.01
    nodes.push(lp)
    out.connect(lp)
    tail = lp
  }
  tail.connect(dest)

  let endsAt = when
  for (const v of recipe.voices) endsAt = Math.max(endsAt, voice(v))

  function voice(v: Voice): number {
    const t0 = when + v.at / 1000
    const a = v.attack / 1000
    const h = v.hold / 1000
    const d = v.decay / 1000
    const span = a + h + d

    const mix = gain(db(v.gain + recipe.level + (opts.gainDb ?? 0)))
    if (v.pan !== undefined) {
      const panner = ctx.createStereoPanner()
      nodes.push(panner)
      panner.pan.setValueAtTime(v.pan, t0)
      if (v.panTo !== undefined) panner.pan.linearRampToValueAtTime(v.panTo, t0 + span)
      mix.connect(panner).connect(out)
    } else {
      mix.connect(out)
    }

    // The main source, through its filter and envelope.
    const src = v.wave === "noise" ? noiseSource(t0) : oscillator(v.wave, v.f!, v.glideFrom, v.glide, t0)
    let head: AudioNode = src
    if (v.filter) {
      const filter = ctx.createBiquadFilter()
      filter.type = v.filter.type
      filter.Q.value = v.filter.q
      filter.frequency.setValueAtTime(v.filter.f, t0)
      if (v.filter.fTo) filter.frequency.exponentialRampToValueAtTime(v.filter.fTo, t0 + span)
      nodes.push(filter)
      head = head.connect(filter)
    }
    const env = gain(0)
    const end = envelope(env.gain, t0, 1, a, h, d)
    stopAt(src, end)
    head.connect(env)
    let envOut: AudioNode = env
    if (v.trem) {
      // A slow swell on the high shimmer of the goal chord. A cosine, so the swell starts at its top.
      const trem = gain(1 - v.trem.depth / 2)
      const lfo = ctx.createOscillator()
      lfo.setPeriodicWave(ctx.createPeriodicWave(new Float32Array([0, 1]), new Float32Array([0, 0])))
      lfo.frequency.value = v.trem.rate
      const depth = gain(v.trem.depth / 2)
      lfo.connect(depth).connect(trem.gain)
      lfo.start(t0)
      stopAt(lfo, end)
      nodes.push(lfo)
      envOut = env.connect(trem)
    }
    envOut.connect(mix)

    // Partials ride the same glide and skip the filter.
    for (const p of v.partials ?? []) {
      const osc = oscillator("sine", v.f! * p.k, v.glideFrom !== undefined ? v.glideFrom * p.k : undefined, v.glide, t0)
      const penv = gain(0)
      osc.connect(penv).connect(mix)
      stopAt(osc, envelope(penv.gain, t0, db(p.gain), a, 0, d * p.decay))
    }

    // The contact: a few milliseconds of band-passed noise, skipping the filter.
    if (v.contact) {
      const noise = noiseSource(t0)
      const bp = ctx.createBiquadFilter()
      bp.type = "bandpass"
      bp.frequency.value = v.contact.bp * bpScale
      bp.Q.value = v.contact.q
      nodes.push(bp)
      const cenv = gain(0)
      noise.connect(bp).connect(cenv).connect(mix)
      stopAt(noise, envelope(cenv.gain, t0, db(v.contact.gain), 0.001, 0, v.contact.decay / 1000))
    }

    return end - STOP_AFTER + RELEASE
  }

  const instance: Instance = {
    startsAt: when,
    endsAt,
    stop(fadeMs) {
      const now = ctx.currentTime
      const end = now + fadeMs / 1000
      out.gain.cancelScheduledValues(now)
      out.gain.setValueAtTime(out.gain.value, now)
      out.gain.linearRampToValueAtTime(0, end)
      for (const [s, at] of sources) {
        if (at <= end) continue
        try {
          stopAt(s, end + 0.002)
        } catch {
          // Already stopped.
        }
      }
    },
  }

  // Free the graph as soon as the last source has ended.
  let left = sources.size
  for (const s of sources.keys()) {
    s.onended = () => {
      if (--left > 0) return
      for (const n of nodes) n.disconnect()
      instance.onDone?.()
    }
  }
  return instance
}

/**
 * Web Audio's compressor always adds make-up gain, 0.6 x the gain its curve takes off a full-scale signal:
 * (1 dB - 1 dB / 20) x 0.6 here. The master takes it back off, so the limiter is level-neutral until it acts.
 */
export const LIMITER_MAKEUP_DB = (1 - 1 / 20) * 0.6

/** The safety limiter on the master: at the palette's levels it never acts. */
export function addLimiter(ctx: BaseAudioContext): DynamicsCompressorNode {
  const limiter = ctx.createDynamicsCompressor()
  limiter.threshold.value = -1
  limiter.knee.value = 0
  limiter.ratio.value = 20
  limiter.attack.value = 0.001
  limiter.release.value = 0.1
  return limiter
}

/** One second of white noise, shared by every noise source of a context. */
export function noiseBuffer(ctx: BaseAudioContext, rng: () => number): AudioBuffer {
  const buffer = ctx.createBuffer(1, ctx.sampleRate, ctx.sampleRate)
  const data = buffer.getChannelData(0)
  for (let i = 0; i < data.length; i++) data[i] = rng() * 2 - 1
  return buffer
}
