// When a sound may play and how loud (sound spec 5.9, 6.1, 6.2, 6.4), and the recipe parameters (4.4).
import assert from "node:assert/strict"
import { test } from "node:test"

import { recipeFor, soundInfo, SPEED_LADDER, speedDegree, speedRun, VIEW_NOTES, type SoundName } from "../src/lib/sound/palette.ts"
import { firstAcrossPages, Gate, Variator, type Conditions, type Origin } from "../src/lib/sound/policy.ts"

const ALL: Conditions = { level: "all", hidden: false, callQuiet: false }
const ask = (gate: Gate, name: SoundName, now: number, when: Conditions = ALL, origin: Origin = "user") => {
  const { tier, essential } = soundInfo(name)
  return gate.check({ name, origin, tier, essential }, when, now)
}

test("each sound keeps its minimum gap", () => {
  const gate = new Gate()
  assert.equal(ask(gate, "tick", 0).play, true)
  assert.equal(ask(gate, "tick", 30).play, false)
  assert.equal(ask(gate, "tick", 41).play, true)
  assert.equal(ask(gate, "bump", 0).play, true)
  assert.equal(ask(gate, "bump", 100).play, false)
  assert.equal(ask(gate, "bump", 151).play, true)
})

test("the user's pause and the treadmill's pause do not block each other", () => {
  const gate = new Gate()
  assert.equal(ask(gate, "pause", 0, ALL, "user").play, true)
  assert.equal(ask(gate, "pause", 100, ALL, "state").play, true)
  assert.equal(ask(gate, "pause", 400, ALL, "user").play, true)
  assert.equal(ask(gate, "pause", 2000, ALL, "state").play, false)
})

test("10.3.10: two error toasts from one failure within a second sound one nope", () => {
  const gate = new Gate()
  assert.equal(ask(gate, "nope", 0).play, true)
  assert.equal(ask(gate, "nope", 300).play, false)
  assert.equal(ask(gate, "nope", 1001).play, true)
})

test("10.3.9: holding ↓ in the calendar for 2 s at 30 Hz: at most 26 sounds, falling to the -8 dB floor", () => {
  const gate = new Gate()
  const played: number[] = []
  for (let t = 0; t < 2000; t += 1000 / 30) {
    const v = ask(gate, "tick", t)
    if (v.play) played.push(v.gainDb)
  }
  assert.ok(played.length <= 26, `${played.length} sounds`)
  assert.equal(played[0], 0)
  assert.ok(played.every((db, i) => i === 0 || db <= played[i - 1]), "never louder than the one before")
  assert.equal(played.at(-1), -8)
})

test("faster is softer resets after 300 ms without the sound", () => {
  const gate = new Gate()
  ask(gate, "tick", 0)
  const second = ask(gate, "tick", 100)
  assert.deepEqual(second, { play: true, gainDb: -1.5 })
  assert.deepEqual(ask(gate, "tick", 500), { play: true, gainDb: 0 })
})

test("10.3.9: speed keeps its trailing edge, so the final key of a burst sounds", () => {
  const gate = new Gate()
  assert.equal(ask(gate, "speed", 0).play, true)
  const late = ask(gate, "speed", 20)
  assert.deepEqual(late, { play: false, trailing: 30 })
  const timers: (() => void)[] = []
  const fired: unknown[] = []
  gate.defer("speed", 1, 30, (fn) => timers.push(fn), (p) => fired.push(p))
  gate.defer("speed", 2, 20, (fn) => timers.push(fn), (p) => fired.push(p))
  gate.defer("speed", 3, 10, (fn) => timers.push(fn), (p) => fired.push(p))
  assert.equal(timers.length, 1, "one timer for the burst")
  timers[0]()
  assert.deepEqual(fired, [3], "the latest request plays")
})

test("the ceiling: at most 12 starts a second, excess touch sounds dropped, the rest kept", () => {
  const gate = new Gate()
  const names: SoundName[] = ["tick", "bump", "home", "view", "toggle.on", "toggle.off", "turn.next", "turn.prev", "zoom.in", "zoom.out", "tick.lit", "speed"]
  for (const [i, n] of names.entries()) assert.equal(ask(gate, n, i).play, true, n)
  assert.equal(ask(gate, "done", 20).play, true, "an answer is never dropped by the ceiling")
  assert.equal(ask(gate, "tick", 100).play, false)
})

test("10.3.11: Essential lets no touch sound through; Off nothing but previews; hidden drops touch", () => {
  const gate = new Gate()
  const essential: Conditions = { ...ALL, level: "essential" }
  for (const n of ["tick", "bump", "view", "speed", "toggle.on", "done", "link.down"] as SoundName[]) assert.equal(ask(gate, n, 0, essential).play, false, n)
  for (const n of ["arm", "count", "start", "goal", "nope", "lost", "link.up", "saved"] as SoundName[]) assert.equal(ask(gate, n, 0, essential).play, true, n)
  const off: Conditions = { ...ALL, level: "off" }
  assert.equal(ask(new Gate(), "goal", 0, off).play, false)
  assert.equal(ask(new Gate(), "goal", 0, off, "preview").play, true)
  assert.equal(ask(new Gate(), "tick", 0, { ...ALL, hidden: true }).play, false)
  assert.equal(ask(new Gate(), "goal", 0, { ...ALL, hidden: true }, "state").play, true)
})

test("call mode: essential only, 6 dB lower", () => {
  const call: Conditions = { ...ALL, callQuiet: true }
  assert.equal(ask(new Gate(), "tick", 0, call).play, false)
  assert.deepEqual(ask(new Gate(), "goal", 0, call, "state"), { play: true, gainDb: -6 })
})

test("variation: touch only, within ±7 cents and ±0.75 dB; speed level only; signatures exact", () => {
  let seed = 1
  const rng = () => ((seed = (seed * 16807) % 2147483647) / 2147483647)
  const v = new Variator(rng)
  for (let i = 0; i < 200; i++) {
    const t = v.draw("tick", "touch")
    assert.ok(Math.abs(t.cents) <= 7 && Math.abs(t.db) <= 0.75 && t.bpScale >= 0.88 && t.bpScale <= 1.12)
  }
  const s = v.draw("speed", "touch")
  assert.equal(s.cents, 0)
  assert.ok(Math.abs(s.db) <= 0.5)
  assert.deepEqual(v.draw("goal", "hero"), { cents: 0, db: 0, bpScale: 1 })
})

test("the speed ladder: degree, glide, detent", () => {
  assert.equal(speedDegree(1, 1, 6), 0)
  assert.equal(speedDegree(6, 1, 6), 10)
  assert.equal(speedDegree(3.5, 1, 6), 5)
  assert.equal(speedDegree(3, 3, 3), 5, "a fixed-speed device sits in the middle")
  const up = recipeFor("speed", { degree: 5, direction: 1, detent: true })
  assert.equal(up.voices[0].f, SPEED_LADDER[5])
  assert.ok(Math.abs(up.voices[0].glideFrom! - SPEED_LADDER[5] / Math.pow(2, 1 / 12)) < 1e-6)
  assert.equal(up.voices.length, 2)
  assert.equal(up.voices[1].f, 2 * SPEED_LADDER[5])
  const flat = recipeFor("speed", { degree: 5, direction: 0 })
  assert.equal(flat.voices[0].glideFrom, undefined)
  assert.equal(flat.voices.length, 1)
})

test("a preset jump runs at most four degrees, always landing on the target", () => {
  assert.deepEqual(speedRun(2, 7), [3, 4, 6, 7])
  assert.deepEqual(speedRun(2, 4), [3, 4])
  assert.deepEqual(speedRun(8, 5), [7, 6, 5])
  assert.deepEqual(speedRun(4, 4), [])
  assert.equal(speedRun(10, 0).at(-1), 0)
})

test("view notes rise 1→5 and lean toward the side moved to", () => {
  const notes = [1, 2, 3, 4, 5].map((view) => recipeFor("view", { view }).voices.find((v) => v.wave === "sine")!.f)
  assert.deepEqual(notes, [...VIEW_NOTES])
  assert.equal(recipeFor("view", { view: 3, viewDirection: -1 }).voices.find((v) => v.wave === "sine")!.pan, -0.15)
})

test("characters change the touch, not the notes", () => {
  const tine = recipeFor("goal", {}, "tine")
  const soft = recipeFor("goal", {}, "soft")
  assert.deepEqual(
    soft.voices.map((v) => [v.f, v.at]),
    tine.voices.map((v) => [v.f, v.at]),
  )
  assert.equal(soft.busLowpass, 2500)
  assert.ok(soft.voices.every((v) => v.attack >= 4))
})

test("a failure both pages learn of is answered by the first page only, within 2 s", () => {
  const shared = new Map<string, string>()
  const storage = { getItem: (k: string) => shared.get(k) ?? null, setItem: (k: string, v: string) => void shared.set(k, v) }
  Object.assign(globalThis, { localStorage: storage })
  try {
    assert.equal(firstAcrossPages("nope", 2000, 10_000), true, "the popover's toast")
    assert.equal(firstAcrossPages("nope", 2000, 10_400), false, "the main window's state rule, same failure")
    assert.equal(firstAcrossPages("nope", 2000, 13_000), true, "a later failure")
  } finally {
    Reflect.deleteProperty(globalThis, "localStorage")
  }
})
