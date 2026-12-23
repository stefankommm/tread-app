/**
 * The three characters: one transform each over the same recipes, so a sound keeps its pitches, rhythm and meaning
 * whichever is chosen. Measured against Tine, no sound moves by more than 0.9 LU, so none needs its own trim.
 */
export type CharacterName = "tine" | "soft" | "clear"

export interface Character {
  /** dB added to every partial. */
  partialDb: number
  /** dB added to every contact. */
  contactDb: number
  /** dB added to every noise voice. */
  swishDb: number
  /** Tonal attacks are at least this long (ms). */
  minAttack: number
  decayScale: number
  /** Hz of a lowpass on each sound's output, or null. */
  busLowpass: number | null
  /** dB added to every sound's level. */
  trimDb: number
}

export const CHARACTERS: Record<CharacterName, Character> = {
  tine: { partialDb: 0, contactDb: 0, swishDb: 0, minAttack: 0, decayScale: 1, busLowpass: null, trimDb: 0 },
  soft: { partialDb: -6, contactDb: -8, swishDb: -4, minAttack: 4, decayScale: 1.15, busLowpass: 2500, trimDb: 0 },
  clear: { partialDb: 4, contactDb: 3, swishDb: 2, minAttack: 0, decayScale: 0.85, busLowpass: null, trimDb: 0 },
}

/** The Settings copy for each character. */
export const CHARACTER_COPY: Record<CharacterName, { label: string; description: string }> = {
  tine: { label: "Tine", description: "Tuned and woody." },
  soft: { label: "Soft", description: "Rounder and darker, for headphones and quiet rooms." },
  clear: { label: "Clear", description: "Brighter, to carry over laptop speakers or a loud treadmill." },
}
