/**
 * The sound settings, kept per Mac in this page's storage like the theme (settings/theme.ts): both web views share
 * it, it applies at once before the API answers, and a change in one view reaches the other through the storage
 * event.
 */
import { useSyncExternalStore } from "react"

import type { CharacterName } from "./characters"

export type SoundLevel = "all" | "essential" | "off"

export interface SoundSettings {
  level: SoundLevel
  /** 0..100; 70 is the palette's own level. */
  volume: number
  character: CharacterName
  /** The treadmill makes its own beeps (countdown, handset), so Tread does not voice them. */
  padBeeps: boolean
  /** While the microphone is in use: only essential sounds, a little softer. */
  quietInCalls: boolean
}

const KEY = "tread-sound"
export const DEFAULT_SOUND: SoundSettings = { level: "all", volume: 70, character: "tine", padBeeps: true, quietInCalls: true }

const pick = <T>(value: unknown, allowed: readonly T[], fallback: T): T => (allowed.includes(value as T) ? (value as T) : fallback)

function read(): SoundSettings {
  try {
    const raw = JSON.parse(localStorage.getItem(KEY) ?? "{}") as Record<string, unknown>
    const volume = typeof raw.volume === "number" && raw.volume >= 0 && raw.volume <= 100 ? Math.round(raw.volume) : DEFAULT_SOUND.volume
    return {
      level: pick(raw.level, ["all", "essential", "off"] as const, DEFAULT_SOUND.level),
      volume,
      character: pick(raw.character, ["tine", "soft", "clear"] as const, DEFAULT_SOUND.character),
      padBeeps: typeof raw.padBeeps === "boolean" ? raw.padBeeps : DEFAULT_SOUND.padBeeps,
      quietInCalls: typeof raw.quietInCalls === "boolean" ? raw.quietInCalls : DEFAULT_SOUND.quietInCalls,
    }
  } catch {
    return DEFAULT_SOUND
  }
}

let current: SoundSettings | null = null
const listeners = new Set<() => void>()

/** The settings now. Read where a sound is decided, so it is never a render behind. */
export function soundSettings(): SoundSettings {
  current ??= read()
  return current
}

export function saveSoundSettings(change: Partial<SoundSettings>) {
  current = { ...soundSettings(), ...change }
  try {
    localStorage.setItem(KEY, JSON.stringify({ v: 1, ...current }))
  } catch {
    // No storage (a private window): the change holds until the page is reloaded.
  }
  for (const listener of listeners) listener()
}

/** Calls `listener` on every change, made here or in the other view. Returns the unsubscribe. */
export function onSoundSettings(listener: () => void) {
  listeners.add(listener)
  const onStorage = (event: StorageEvent) => {
    if (event.key !== KEY && event.key !== null) return
    current = read()
    listener()
  }
  window.addEventListener("storage", onStorage)
  return () => {
    listeners.delete(listener)
    window.removeEventListener("storage", onStorage)
  }
}

export function useSoundSettings(): SoundSettings {
  return useSyncExternalStore(onSoundSettings, soundSettings)
}

/** Master gain in dB for a volume: 40 log10(v / 70), so 70 is 0 dB, 100 is +6.2 dB and 35 is -12 dB. */
export function volumeDb(volume: number): number {
  return volume <= 0 ? -Infinity : 40 * Math.log10(volume / 70)
}
