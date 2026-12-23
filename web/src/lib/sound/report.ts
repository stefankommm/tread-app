/**
 * Dev only (window.__treadSound.report()): renders every sound of every character offline in this browser's own
 * Web Audio engine and measures it, so a browser test can hold WebKit's rendering to the same numbers as the
 * node check (scripts/sound-check.mjs).
 */
import { CHARACTERS, type CharacterName } from "./characters"
import { metrics, type Metrics } from "./metrics"
import { renderOffline, testSounds } from "./offline"

export async function report(): Promise<{ character: CharacterName; name: string; metrics: Metrics }[]> {
  const out: { character: CharacterName; name: string; metrics: Metrics }[] = []
  for (const character of Object.keys(CHARACTERS) as CharacterName[]) {
    for (const t of testSounds()) {
      const { L, R } = await renderOffline(OfflineAudioContext, t.parts, character)
      out.push({ character, name: t.name, metrics: metrics(L, R) })
    }
  }
  return out
}
