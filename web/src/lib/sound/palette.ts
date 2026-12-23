/**
 * The sounds as data. palette.json holds the canonical recipes (the Tine character, at the default volume); this
 * module types them, fills in the two parametric sounds (speed and view) and applies a character, so what the
 * engine plays, what the offline check renders and what the sound check auditions is always one recipe.
 */
import data from "./palette.json"

import { CHARACTERS, type Character, type CharacterName } from "./characters"

export type Tier = "touch" | "answer" | "belt" | "moment" | "hero"

export interface PartialTone {
  /** Multiple of the voice's frequency. */
  k: number
  /** dB relative to the voice. */
  gain: number
  /** Multiple of the voice's decay. */
  decay: number
}

/** A short burst of band-passed noise on the attack: the "contact" of a mallet on a tine. */
export interface Contact {
  gain: number
  bp: number
  q: number
  decay: number
}

export interface Filter {
  type: "lowpass" | "bandpass"
  f: number
  /** Swept exponentially to this over the voice's length. */
  fTo?: number
  /** Lowpass: dB (Web Audio's definition, -3.01 is Butterworth). Bandpass: linear. */
  q: number
}

/** One voice. Times in ms, `f` in Hz, `gain` the envelope's peak in dBFS at the default volume. */
export interface Voice {
  wave: "sine" | "triangle" | "noise"
  f?: number
  at: number
  gain: number
  attack: number
  hold: number
  decay: number
  partials?: PartialTone[]
  contact?: Contact
  filter?: Filter
  glideFrom?: number
  glide?: number
  pan?: number
  panTo?: number
  trem?: { rate: number; depth: number }
}

/** A sound ready to render: voices already parametrised and with the character applied. */
export interface Recipe {
  tier: Tier
  essential: boolean
  /** dB added to every voice. */
  level: number
  voices: Voice[]
  /** Hz of a Butterworth lowpass on the sound's output (the Soft character), or null. */
  busLowpass: number | null
}

interface RawSound {
  tier: Tier
  essential: boolean
  level: number
  feel: string
  extends?: string
  voices?: Voice[]
  addVoices?: Voice[]
  detent?: { k: number; at: number; gain: number; attack: number; hold: number; decay: number }
}

const palette = data as unknown as { SPEED_LADDER: number[]; VIEW_NOTES: number[]; sounds: Record<SoundName, RawSound> }

export type SoundName =
  | "tick"
  | "tick.lit"
  | "turn.next"
  | "turn.prev"
  | "zoom.in"
  | "zoom.out"
  | "home"
  | "view"
  | "toggle.on"
  | "toggle.off"
  | "speed"
  | "bump"
  | "done"
  | "arm"
  | "link.up"
  | "link.down"
  | "lost"
  | "nope"
  | "count"
  | "start"
  | "pause"
  | "saved"
  | "goal"
  | "goal.best"

export const SOUND_NAMES = Object.keys(palette.sounds) as SoundName[]
export const SPEED_LADDER: readonly number[] = palette.SPEED_LADDER
export const VIEW_NOTES: readonly number[] = palette.VIEW_NOTES

export function soundInfo(name: SoundName): { tier: Tier; essential: boolean; feel: string } {
  const s = palette.sounds[name]
  return { tier: s.tier, essential: s.essential, feel: s.feel }
}

/** What makes one play of a parametric sound different from another. */
export interface SoundParams {
  /** speed: the ladder degree, 0..10. */
  degree?: number
  /** speed: where the pitch pulls from (1 faster, -1 slower, 0 no glide). */
  direction?: 1 | -1 | 0
  /** speed: the target is a whole number in the unit shown. */
  detent?: boolean
  /** view: 1 Today .. 5 Settings. */
  view?: number
  /** view: -1 when moving to an earlier view, 1 to a later one. */
  viewDirection?: 1 | -1 | 0
}

const SEMITONE = Math.pow(2, 1 / 12)

/** The recipe for one play of `name` in `character`. */
export function recipeFor(name: SoundName, params: SoundParams = {}, character: CharacterName = "tine"): Recipe {
  const raw = palette.sounds[name]
  let voices: Voice[] = raw.extends ? [...(palette.sounds[raw.extends as SoundName].voices ?? []), ...(raw.addVoices ?? [])] : (raw.voices ?? [])

  if (name === "speed") {
    const degree = Math.min(10, Math.max(0, Math.round(params.degree ?? 5)))
    const f = SPEED_LADDER[degree]
    const direction = params.direction ?? 0
    const { glideFrom: _from, glide: _glide, ...base } = voices[0]
    const voice: Voice = direction === 0 ? { ...base, f } : { ...base, f, glideFrom: direction > 0 ? f / SEMITONE : f * SEMITONE, glide: voices[0].glide }
    voices = [voice]
    if (params.detent && raw.detent) {
      const { k, ...detent } = raw.detent
      voices.push({ wave: "sine", ...detent, f: f * k })
    }
  } else if (name === "view") {
    const n = Math.min(5, Math.max(1, params.view ?? 1))
    const pan = params.viewDirection ? params.viewDirection * 0.15 : undefined
    voices = voices.map((v) => (v.wave === "noise" ? v : { ...v, f: VIEW_NOTES[n - 1], ...(pan !== undefined ? { pan } : {}) }))
  }

  return applyCharacter({ tier: raw.tier, essential: raw.essential, level: raw.level, voices, busLowpass: null }, CHARACTERS[character])
}

/** A character is a cheap transform over the same recipe: same pitches and rhythms, a different touch. */
function applyCharacter(recipe: Recipe, c: Character): Recipe {
  const voices = recipe.voices.map((v): Voice => {
    if (v.wave === "noise") return { ...v, gain: v.gain + c.swishDb }
    return {
      ...v,
      attack: Math.max(v.attack, c.minAttack),
      decay: v.decay * c.decayScale,
      partials: v.partials?.map((p) => ({ ...p, gain: p.gain + c.partialDb })),
      contact: v.contact && { ...v.contact, gain: v.contact.gain + c.contactDb },
    }
  })
  return { ...recipe, level: recipe.level + c.trimDb, voices, busLowpass: c.busLowpass }
}

/** The speed's ladder degree for a target speed on a device's range. */
export function speedDegree(kmh: number, min: number, max: number): number {
  if (max <= min) return 5
  return Math.min(10, Math.max(0, Math.round((10 * (kmh - min)) / (max - min))))
}

/**
 * A preset jump as a short run up or down the ladder: the degrees after `from` up to and including `to`, at most
 * four evenly spaced (always ending on `to`). Empty when both share a degree.
 */
export function speedRun(from: number, to: number): number[] {
  if (from === to) return []
  const dir = Math.sign(to - from)
  const all: number[] = []
  for (let d = from + dir; dir > 0 ? d <= to : d >= to; d += dir) all.push(d)
  if (all.length <= 4) return all
  return [3, 2, 1, 0].map((i) => all[all.length - 1 - Math.round((i * (all.length - 1)) / 3)])
}
