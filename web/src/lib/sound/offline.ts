/**
 * Renders sounds offline with the app's own renderSound, for the acceptance checks: scripts/sound-check.mjs (in
 * node-web-audio-api) and the dev-only report hook (in the browser's engine). Variation off, seeded noise, the
 * default volume, no limiter unless asked.
 */
import type { CharacterName } from "./characters"
import { recipeFor, SOUND_NAMES, type Recipe, type SoundName, type SoundParams } from "./palette"
import { addLimiter, LIMITER_MAKEUP_DB, noiseBuffer, renderSound } from "./render"
import { SR } from "./metrics"

export interface Part {
  sound: SoundName
  params?: SoundParams
  /** dB on top of the recipe. */
  gainDb?: number
}

/** One measured render: a sound, a parametric variant of one, or several at the same instant. */
export interface TestSound {
  name: string
  parts: Part[]
}

/** The sounds the acceptance tables name: every fixed sound, the speed and view variants, and the stacks. */
export function testSounds(): TestSound[] {
  const single = SOUND_NAMES.filter((n) => n !== "speed" && n !== "view").map((sound) => ({ name: sound, parts: [{ sound }] }))
  const speed = (degree: number, direction: 1 | -1, detent: boolean): Part => ({ sound: "speed", params: { degree, direction, detent } })
  const real = (volumeDb: number): Part[] => [
    { sound: "goal", gainDb: volumeDb },
    { sound: "nope", gainDb: volumeDb - 9 },
    { ...speed(10, 1, true), gainDb: volumeDb - 9 },
    { sound: "tick", gainDb: volumeDb - 9 },
  ]
  return [
    ...single,
    { name: "speed@0", parts: [speed(0, -1, false)] },
    { name: "speed@5", parts: [speed(5, 1, false)] },
    { name: "speed@5+detent", parts: [speed(5, 1, true)] },
    { name: "speed@10+detent", parts: [speed(10, 1, true)] },
    ...[1, 2, 3, 4, 5].map((view) => ({ name: `view@${view}`, parts: [{ sound: "view" as const, params: { view } }] })),
    { name: "stack.real@vol70", parts: real(0) },
    { name: "stack.real@vol100", parts: real(6.2) },
    {
      name: "count+start@vol100",
      parts: [
        { sound: "count", gainDb: 6.2 },
        { sound: "start", gainDb: 6.2 },
      ],
    },
  ]
}

/** The seeded generator the checks use for noise (mulberry32). */
export function mulberry32(seed: number): () => number {
  let a = seed >>> 0
  return () => {
    a = (a + 0x6d2b79f5) >>> 0
    let t = a
    t = Math.imul(t ^ (t >>> 15), t | 1)
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61)
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296
  }
}

type OfflineCtor = new (channels: number, length: number, sampleRate: number) => OfflineAudioContext

export async function renderOffline(
  Offline: OfflineCtor,
  parts: Part[],
  character: CharacterName,
  { limiter = false, seed = 1 }: { limiter?: boolean; seed?: number } = {},
): Promise<{ L: Float32Array; R: Float32Array; recipes: Recipe[]; reduction: number }> {
  const recipes = parts.map((p) => recipeFor(p.sound, p.params, character))
  const end = Math.max(...recipes.map((r) => Math.max(...r.voices.map((v) => (v.at + v.attack + v.hold + v.decay) / 1000))))
  const ctx = new Offline(2, Math.ceil((end + 0.046) * SR), SR)
  const noise = noiseBuffer(ctx, mulberry32(seed))
  let dest: AudioNode = ctx.destination
  // The most gain the limiter took off (dB, 0 or below), read every two render quanta (5.3 ms).
  let reduction = 0
  if (limiter) {
    const l = addLimiter(ctx)
    const trim = ctx.createGain()
    trim.gain.value = Math.pow(10, -LIMITER_MAKEUP_DB / 20)
    trim.connect(l).connect(ctx.destination)
    dest = trim
    for (let frame = 256; frame < ctx.length; frame += 256) {
      void ctx.suspend(frame / SR).then(() => {
        reduction = Math.min(reduction, l.reduction)
        void ctx.resume()
      })
    }
  }
  parts.forEach((p, i) => renderSound(ctx, dest, recipes[i], 0, { gainDb: p.gainDb, noise, noiseOffset: () => 0 }))
  const out = await ctx.startRendering()
  return { L: out.getChannelData(0), R: out.getChannelData(1), recipes, reduction }
}
