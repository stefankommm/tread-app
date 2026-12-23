// The sound settings (sound spec 7): defaults, bad values, the volume law, and a change made in the other view.
import assert from "node:assert/strict"
import { test } from "node:test"

// Two web views share one origin's storage; here one page, with the other view's write arriving as a storage event.
const store = new Map<string, string>()
Object.assign(globalThis, {
  window: new EventTarget(),
  localStorage: { getItem: (k: string) => store.get(k) ?? null, setItem: (k: string, v: string) => void store.set(k, v), removeItem: (k: string) => void store.delete(k) },
})

const { DEFAULT_SOUND, onSoundSettings, saveSoundSettings, soundSettings, volumeDb } = await import("../src/lib/sound/settings.ts")

test("defaults, and an out-of-range or unreadable field takes its default", () => {
  assert.deepEqual(soundSettings(), DEFAULT_SOUND)
})

test("the volume law: 70 is 0 dB, 100 is +6.2, 50 is -5.8, 35 is -12, 10 is -33.8, 0 is muted", () => {
  for (const [v, db] of [[70, 0], [100, 6.2], [50, -5.8], [35, -12.0], [10, -33.8]]) assert.equal(Number(volumeDb(v).toFixed(1)), db)
  assert.equal(volumeDb(0), -Infinity)
})

test("10.3.12: a change in one view applies in the other through the storage event", () => {
  const heard: string[] = []
  const off = onSoundSettings(() => heard.push(soundSettings().level))
  store.set("tread-sound", JSON.stringify({ v: 1, level: "essential", volume: 400, character: "loud", padBeeps: false }))
  window.dispatchEvent(Object.assign(new Event("storage"), { key: "tread-sound" }))
  assert.deepEqual(heard, ["essential"])
  assert.equal(soundSettings().volume, 70, "400 is out of range")
  assert.equal(soundSettings().character, "tine", "an unknown character")
  assert.equal(soundSettings().padBeeps, false)
  off()
})

test("a change here is written for the other view", () => {
  saveSoundSettings({ character: "soft" })
  assert.equal(JSON.parse(store.get("tread-sound")!).character, "soft")
  assert.equal(JSON.parse(store.get("tread-sound")!).v, 1)
})
