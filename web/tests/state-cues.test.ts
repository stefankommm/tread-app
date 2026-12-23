// The treadmill's and the day's sounds (sound spec 5.4–5.6, tests 10.3 items 2–8), driven with a fake clock.
import assert from "node:assert/strict"
import { readFileSync } from "node:fs"
import { test } from "node:test"

import type { AppState, BeltState, ConnectionPhase } from "../src/lib/api-types.ts"
import type { Link } from "../src/lib/live-state.ts"
import type { ClaimCommand } from "../src/lib/sound/policy.ts"
import type { Step } from "../src/lib/sound/sound.ts"
import { StateCues } from "../src/lib/sound/state-machine.ts"

interface World {
  now: number
  played: { name: string; at: number; gainDb?: number }[]
  runs: { steps: Step[]; at: number; cancelled: boolean }[]
  storage: Map<string, string>
  claims: Map<ClaimCommand, number>
  padBeeps: boolean
  timers: { due: number; fn: () => void; id: number }[]
  /** The walks the "Walk saved" notice was shown for. */
  notices: number[]
}

function harness(world: Partial<World> = {}) {
  const w: World = { now: 0, played: [], runs: [], storage: new Map(), claims: new Map(), padBeeps: true, timers: [], notices: [], ...world }
  let ids = 0
  const cues = new StateCues({
    play: (name, o) => w.played.push({ name, at: w.now, gainDb: o?.gainDb }),
    run: (steps) => {
      const r = { steps, at: w.now, cancelled: false }
      w.runs.push(r)
      for (const s of steps) w.played.push({ name: s.name, at: w.now + s.at })
      return { lastOnset: w.now + Math.max(...steps.map((s) => s.at)), cancel: () => (r.cancelled = true) }
    },
    now: () => w.now,
    setTimeout: (fn, ms) => {
      const id = ++ids
      w.timers.push({ due: w.now + ms, fn, id })
      return id
    },
    clearTimeout: (id) => (w.timers = w.timers.filter((t) => t.id !== id)),
    padBeeps: () => w.padBeeps,
    claimed: (command, ms) => w.now - (w.claims.get(command) ?? -Infinity) < ms,
    load: (key) => w.storage.get(key) ?? null,
    store: (key, value) => void w.storage.set(key, value),
    units: () => "metric",
    keepAwake: () => {},
    walkSaved: (walk) => w.notices.push(walk.id),
  })
  /** Moves the clock, firing the timers that fall due. */
  const advance = (ms: number) => {
    const end = w.now + ms
    for (;;) {
      const next = w.timers.filter((t) => t.due <= end).sort((a, b) => a.due - b.due)[0]
      if (!next) break
      w.timers = w.timers.filter((t) => t !== next)
      w.now = next.due
      next.fn()
    }
    w.now = end
  }
  const feed = (state: AppState, link: Link = "live") => cues.feed({ app: state, link })
  const names = () => w.played.map((p) => p.name)
  return { w, cues, feed, advance, names }
}

interface Shape {
  phase?: ConnectionPhase
  belt?: BeltState
  countdown?: number | null
  speed?: number
  session?: { id: number; activeSeconds: number } | null
  steps?: number
  goal?: number
  goalMet?: boolean
  date?: string
  bluetooth?: AppState["bluetooth"]
  problem?: string | null
}

function state(s: Shape = {}): AppState {
  const phase = s.phase ?? "connected"
  const steps = s.steps ?? 6000
  const goal = s.goal ?? 10_000
  return {
    now: "2026-11-25T10:00:00+01:00",
    bluetooth: s.bluetooth ?? "poweredOn",
    connection: {
      phase,
      problem: s.problem ?? null,
      autoConnect: true,
      device:
        phase === "connected"
          ? {
              id: 1,
              driverId: "x",
              driverName: "X",
              name: "Pad",
              manufacturer: null,
              model: null,
              firmware: null,
              details: {},
              capabilities: { minSpeedKmh: 1, maxSpeedKmh: 6, speedStepKmh: 0.1, canStart: true, canPause: true, canSetSpeed: true, reportsSteps: true, reportsEnergy: true },
            }
          : null,
    },
    telemetry:
      phase === "connected"
        ? { timestamp: "", state: s.belt ?? "idle", speedKmh: s.speed ?? 0, elapsedSeconds: 0, distanceKm: 0, energyKcal: null, steps: null, countdownSeconds: s.countdown ?? null }
        : null,
    session: s.session ? { id: s.session.id, startedAt: "", activeSeconds: s.session.activeSeconds, steps: 0, distanceKm: 0, energyKcal: 0, avgSpeedKmh: 0, maxSpeedKmh: 0, speedTrail: [] } : null,
    today: { date: s.date ?? "2026-11-25", steps, distanceKm: 0, energyKcal: 0, activeSeconds: 0, sessions: 0, goal, goalMet: s.goalMet ?? steps >= goal, bySource: {} },
    streakDays: 0,
  }
}

/** A harness past its first 1.5 s with a baseline state seen. */
function started(first: Shape = {}, world: Partial<World> = {}) {
  const h = harness(world)
  h.advance(2000)
  h.feed(state(first))
  return h
}

test("10.3.2: the baseline says nothing: first state, after a long gap, after unreachable, while the page settles", () => {
  const h = harness()
  h.feed(state({ steps: 6000 }))
  h.advance(500)
  h.feed(state({ steps: 12_000 }))
  assert.deepEqual(h.names(), [], "page younger than 1.5 s")

  const g = started({ steps: 9900 })
  g.advance(21_000)
  g.feed(state({ steps: 10_100 }))
  assert.deepEqual(g.names(), [], "a state after 21 s of nothing")

  const u = started({ phase: "connected", belt: "idle" })
  u.advance(1000)
  u.feed(state({ phase: "connected" }), "unreachable")
  u.advance(1000)
  u.feed(state({ phase: "reconnecting" }), "live")
  assert.deepEqual(u.names(), [], "the first state after unreachable")
})

test("10.3.3: goal once per date, also across a reload, and for steps added by hand", () => {
  const h = started({ steps: 9900 })
  h.advance(1000)
  h.feed(state({ steps: 10_400 }))
  assert.deepEqual(h.names(), ["goal"])
  h.advance(1000)
  h.feed(state({ steps: 9000, goalMet: false }))
  h.advance(1000)
  h.feed(state({ steps: 11_000 }))
  assert.deepEqual(h.names(), ["goal"], "not twice the same day")

  // A reload: a new page, the same storage.
  const r = started({ steps: 9900 }, { storage: h.w.storage })
  r.advance(1000)
  r.feed(state({ steps: 10_400 }))
  assert.deepEqual(r.names(), [])

  // 3000 steps added by hand land in one state.
  const m = started({ steps: 8000 })
  m.advance(1000)
  m.feed(state({ steps: 11_000 }))
  assert.deepEqual(m.names(), ["goal"])
})

test("10.3.3: lowering the goal past today's steps is not an achievement; nor is a new date", () => {
  const h = started({ steps: 8000, goal: 10_000 })
  h.advance(1000)
  h.feed(state({ steps: 8000, goal: 8000 }))
  h.advance(5000)
  h.feed(state({ steps: 8100, goal: 8000 }))
  assert.deepEqual(h.names(), [])

  const d = started({ steps: 12_000, goalMet: false, date: "2026-11-24" })
  d.advance(1000)
  d.feed(state({ steps: 12_000, date: "2026-11-25" }))
  assert.deepEqual(d.names(), [])
})

test("10.3.4: goal and best in one diff play only goal.best; a walk ending within 600 ms of the goal plays only goal", () => {
  const h = started({ steps: 9900 })
  h.cues.setStats({ lifetime: { daysActive: 40 }, bestDay: { date: "2026-10-01", steps: 10_000 } } as never)
  h.advance(1000)
  h.feed(state({ steps: 9950 }))
  h.advance(1000)
  h.feed(state({ steps: 10_500 }))
  assert.deepEqual(h.names(), ["goal.best"])
  assert.equal(h.w.storage.get("tread-sound-goal"), "2026-11-25")

  const s = started({ steps: 9900, session: { id: 7, activeSeconds: 900 } })
  s.advance(1000)
  s.feed(state({ steps: 10_100, session: { id: 7, activeSeconds: 901 } }))
  s.advance(300)
  s.feed(state({ steps: 10_100, session: null }))
  s.advance(2000)
  assert.deepEqual(s.names(), ["goal"])

  // The walk ends first and the goal comes inside the 600 ms: the goal cancels the saved.
  const t = started({ steps: 9900, session: { id: 8, activeSeconds: 900 } })
  t.advance(1000)
  t.feed(state({ steps: 9900, session: null }))
  t.advance(300)
  t.feed(state({ steps: 10_100 }))
  t.advance(2000)
  assert.deepEqual(t.names(), ["goal"])
})

test("best-day guards: too little history, or a best under 1000 steps, never chime", () => {
  const h = started({ steps: 9000, goal: 5000 })
  h.cues.setStats({ lifetime: { daysActive: 5 }, bestDay: { date: "2026-10-01", steps: 9500 } } as never)
  h.advance(1000)
  h.feed(state({ steps: 9100, goal: 5000 }))
  h.advance(1000)
  h.feed(state({ steps: 9600, goal: 5000 }))
  assert.deepEqual(h.names(), [])
})

test("10.3.5: with the pad audible, a handset start is silent and a Tread start sounds start, never count", () => {
  const h = started({ belt: "idle" })
  h.advance(1000)
  h.feed(state({ belt: "starting", countdown: 3 }))
  h.advance(3000)
  h.feed(state({ belt: "running", speed: 2 }))
  assert.deepEqual(h.names(), [], "the handset's start: the pad speaks")

  const t = started({ belt: "idle" })
  t.w.claims.set("start", t.w.now)
  t.advance(500)
  t.feed(state({ belt: "starting", countdown: 3 }))
  t.advance(3000)
  t.feed(state({ belt: "running", speed: 2 }))
  assert.deepEqual(t.names(), ["start"])
})

test("10.3.5: with the pad muted, n counts 1 s apart on the audio clock, then start 250 ms after the last", () => {
  const h = started({ belt: "idle" }, { padBeeps: false })
  h.advance(1000)
  h.feed(state({ belt: "starting", countdown: 3 }))
  assert.deepEqual(h.w.runs[0].steps.map((s) => [s.name, s.at]), [["count", 0], ["count", 1000], ["count", 2000]])
  const lastCount = h.w.runs[0].at + 2000
  h.advance(1000)
  h.feed(state({ belt: "starting", countdown: 2 }))
  h.advance(1000)
  h.feed(state({ belt: "starting", countdown: 1 }))
  assert.equal(h.w.runs.length, 1, "in step with the pad: no recount")
  h.advance(100)
  h.feed(state({ belt: "running", speed: 2 }))
  h.advance(1000)
  const start = h.w.played.find((p) => p.name === "start")!
  assert.ok(start.at >= lastCount + 250, `start at ${start.at - lastCount} ms after the last count`)
})

test("the start waiting for the last count is dropped when the belt stops within that wait", () => {
  const h = started({ belt: "idle" }, { padBeeps: false })
  h.advance(1000)
  h.feed(state({ belt: "starting", countdown: 3 }))
  h.advance(2000)
  h.feed(state({ belt: "starting", countdown: 1 }))
  h.advance(100)
  h.feed(state({ belt: "running", speed: 2 }))
  h.advance(100) // the start is due 150 ms after running: 250 ms after the last count
  h.feed(state({ belt: "paused", speed: 0 }))
  h.advance(2000)
  assert.ok(!h.names().includes("start"), `heard ${h.names().join(", ")}`)
})

test("10.3.5: leaving starting early cancels the counts still to come", () => {
  const h = started({ belt: "idle" }, { padBeeps: false })
  h.advance(1000)
  h.feed(state({ belt: "starting", countdown: 3 }))
  h.advance(800)
  h.feed(state({ belt: "idle" }))
  assert.equal(h.w.runs[0].cancelled, true)
})

test("the pad's countdown drifting from ours by more than 400 ms recounts from its number", () => {
  const h = started({ belt: "idle" }, { padBeeps: false })
  h.advance(1000)
  h.feed(state({ belt: "starting", countdown: 3 }))
  h.advance(300)
  h.feed(state({ belt: "starting", countdown: 2 }))
  assert.equal(h.w.runs.length, 2)
  assert.equal(h.w.runs[0].cancelled, true)
  assert.deepEqual(h.w.runs[1].steps.map((s) => s.at), [0, 1000])
})

test("10.3.6: a start claimed by the popover sounds start once in the main window", () => {
  const h = started({ belt: "paused", session: { id: 3, activeSeconds: 400 } })
  h.w.claims.set("start", h.w.now) // written by the popover page into the shared storage
  h.advance(400)
  h.feed(state({ belt: "starting", countdown: 3, session: { id: 3, activeSeconds: 400 } }))
  h.advance(3000)
  h.feed(state({ belt: "running", speed: 3, session: { id: 3, activeSeconds: 401 } }))
  h.advance(1000)
  h.feed(state({ belt: "running", speed: 3, session: { id: 3, activeSeconds: 402 } }))
  assert.deepEqual(h.names(), ["start"])
})

test("10.3.6: the popover never mounts the state sounds; the main window does", () => {
  const mini = readFileSync(new URL("../src/views/mini/index.tsx", import.meta.url), "utf8")
  const providers = readFileSync(new URL("../src/app/providers.tsx", import.meta.url), "utf8")
  const app = readFileSync(new URL("../src/app/app.tsx", import.meta.url), "utf8")
  for (const source of [mini, providers]) assert.ok(!/StateSounds|useStateCues/.test(source))
  assert.ok(/<StateSounds \/>/.test(app))
})

test("10.3.7: ending a walk sounds saved and no pause; a 30 s walk ended from Tread sounds pause, no saved", () => {
  const h = started({ belt: "running", speed: 3, session: { id: 11, activeSeconds: 1200 } }, { padBeeps: false })
  h.w.claims.set("end", h.w.now)
  h.advance(1000)
  h.feed(state({ belt: "paused", session: { id: 11, activeSeconds: 1201 } }))
  h.advance(1000)
  h.feed(state({ belt: "idle", session: null }))
  h.advance(2000)
  assert.deepEqual(h.names(), ["saved"])
  h.advance(1000)
  h.feed(state({ belt: "idle", session: null }))
  assert.deepEqual(h.names(), ["saved"], "once per walk")

  const s = started({ belt: "running", speed: 3, session: { id: 12, activeSeconds: 30 } })
  s.w.claims.set("end", s.w.now)
  s.advance(1000)
  s.feed(state({ belt: "idle", session: null }))
  s.advance(2000)
  assert.deepEqual(s.names(), ["pause"])
})

test("the walk-saved notice comes with the saved sound, once per walk, never for a short walk or an old one", () => {
  const h = started({ belt: "running", speed: 3, session: { id: 21, activeSeconds: 1200 } })
  h.advance(1000)
  h.feed(state({ belt: "idle", session: null }))
  h.advance(2000)
  assert.deepEqual(h.w.notices, [21])
  assert.deepEqual(h.names(), ["saved"])
  h.feed(state({ belt: "idle", session: null }))
  assert.deepEqual(h.w.notices, [21], "once per walk")

  // Under a minute on the belt: neither the sound nor the notice.
  const s = started({ belt: "running", speed: 3, session: { id: 22, activeSeconds: 30 } })
  s.advance(1000)
  s.feed(state({ belt: "idle", session: null }))
  s.advance(2000)
  assert.deepEqual(s.w.notices, [])

  // A walk that ended before the page looked (the page opened, or came back after a gap): nothing.
  const p = harness()
  p.feed(state({ belt: "running", speed: 3, session: { id: 23, activeSeconds: 900 } }))
  p.advance(500)
  p.feed(state({ belt: "idle", session: null }))
  p.advance(2000)
  assert.deepEqual(p.w.notices, [])

  // The goal's chime stands for the moment, but the walk was still saved: the notice shows without the sound.
  const g = started({ steps: 9900, session: { id: 24, activeSeconds: 900 } })
  g.advance(1000)
  g.feed(state({ steps: 10_100, session: { id: 24, activeSeconds: 901 } }))
  g.advance(300)
  g.feed(state({ steps: 10_100, session: null }))
  g.advance(2000)
  assert.deepEqual(g.names(), ["goal"])
  assert.deepEqual(g.w.notices, [24])
})

test("a handset pause with the pad muted sounds once it holds for 800 ms; a flicker does not", () => {
  const h = started({ belt: "running", speed: 3, session: { id: 1, activeSeconds: 100 } }, { padBeeps: false })
  h.advance(1000)
  h.feed(state({ belt: "paused", session: { id: 1, activeSeconds: 100 } }))
  h.advance(300)
  h.feed(state({ belt: "running", speed: 3, session: { id: 1, activeSeconds: 101 } }))
  h.advance(1000)
  assert.ok(!h.names().includes("pause"), "the flicker")
  h.feed(state({ belt: "paused", session: { id: 1, activeSeconds: 101 } }))
  h.advance(1000)
  assert.equal(h.names().filter((n) => n === "pause").length, 1)
})

test("10.3.8: the pad switched off after the day's walking is not a failure; mid-walk it is, after 3 s; a blip is nothing", () => {
  const h = started({ belt: "idle" })
  h.advance(40_000)
  h.feed(state({ belt: "idle" }))
  h.advance(1000)
  h.feed(state({ phase: "reconnecting" }))
  h.advance(5000)
  assert.deepEqual(h.names(), [])

  const w = started({ belt: "running", speed: 3, session: { id: 4, activeSeconds: 300 } })
  w.advance(1000)
  w.feed(state({ phase: "reconnecting", session: { id: 4, activeSeconds: 300 } }))
  w.advance(2900)
  assert.deepEqual(w.names(), [])
  w.advance(200)
  assert.deepEqual(w.names(), ["lost"])

  const b = started({ belt: "running", speed: 3, session: { id: 5, activeSeconds: 300 } })
  b.advance(1000)
  b.feed(state({ phase: "reconnecting", session: { id: 5, activeSeconds: 300 } }))
  b.advance(2000)
  b.feed(state({ belt: "running", speed: 3, session: { id: 5, activeSeconds: 302 } }))
  b.advance(5000)
  assert.deepEqual(b.names(), [], "a 2 s blip")
})

test("link.up for a connect, but not after a silent blip; nope only for a failed connect Tread asked for", () => {
  const h = started({ phase: "disconnected" })
  h.advance(1000)
  h.feed(state({ phase: "scanning" }))
  h.advance(1000)
  h.feed(state({ phase: "connected" }))
  assert.deepEqual(h.names(), ["link.up"])

  const f = started({ phase: "disconnected" })
  f.advance(1000)
  f.feed(state({ phase: "scanning" }))
  f.advance(1000)
  f.feed(state({ phase: "disconnected", problem: "No treadmill found." }))
  assert.deepEqual(f.names(), [], "an automatic attempt stays silent")
  f.w.claims.set("connect", f.w.now)
  f.advance(1000)
  f.feed(state({ phase: "scanning" }))
  f.advance(1000)
  f.feed(state({ phase: "disconnected", problem: "No treadmill found." }))
  assert.deepEqual(f.names(), ["nope"])
})

test("Tread unreachable during a walk: lost, once per outage", () => {
  const h = started({ belt: "running", speed: 3, session: { id: 9, activeSeconds: 100 } })
  h.advance(1000)
  h.feed(state({ belt: "running", speed: 3, session: { id: 9, activeSeconds: 100 } }), "unreachable")
  assert.deepEqual(h.names(), ["lost"])
})

test("with the pad muted, a handset speed change sounds once, at the speed it settled on, 6 dB down", () => {
  const h = started({ belt: "running", speed: 3, session: { id: 2, activeSeconds: 100 } }, { padBeeps: false })
  for (let i = 0; i < 6; i++) {
    h.advance(1000)
    h.feed(state({ belt: "running", speed: 3, session: { id: 2, activeSeconds: 100 } }))
  }
  for (const speed of [3.5, 4, 4.5]) {
    h.advance(1000)
    h.feed(state({ belt: "running", speed, session: { id: 2, activeSeconds: 100 } }))
  }
  h.advance(3000)
  assert.deepEqual(h.w.played, [{ name: "speed", at: h.w.played[0]?.at, gainDb: -6 }])
  assert.equal(h.w.played[0].at, 2000 + 6000 + 3000 + 1200)
})

test("the belt climbing to its start speed is part of the start", () => {
  const h = started({ belt: "idle" }, { padBeeps: false })
  h.advance(1000)
  h.feed(state({ belt: "running", speed: 1.5 }))
  h.advance(1000)
  h.feed(state({ belt: "running", speed: 2 }))
  h.advance(1000)
  h.feed(state({ belt: "running", speed: 2.5 }))
  h.advance(3000)
  assert.deepEqual(h.names(), ["start"])
})

test("review: a quiet but healthy stream keeps its state current, so steps added by hand after a quiet minute chime", () => {
  // Nothing connected: the stream sends only 15 s heartbeats, which publish no state.
  const h = started({ phase: "disconnected", steps: 9000 })
  for (let i = 0; i < 6; i++) {
    h.advance(15_000)
    h.cues.heard(h.w.now)
  }
  h.advance(400)
  h.cues.heard(h.w.now)
  h.feed(state({ phase: "disconnected", steps: 10_500 }))
  assert.deepEqual(h.names(), ["goal"])
})

test("review: a gap in the answers (the Mac slept) still makes the next state a baseline", () => {
  const h = started({ phase: "disconnected", steps: 9000 })
  h.cues.heard(h.w.now)
  h.advance(15_000)
  h.cues.heard(h.w.now)
  h.advance(5 * 60_000)
  h.cues.heard(h.w.now)
  h.feed(state({ phase: "disconnected", steps: 10_500 }))
  assert.deepEqual(h.names(), [], "the goal was met while nobody listened")
})

test("review: a reload on a day whose goal is already met is silent, also when the state then changes", () => {
  const storage = new Map<string, string>()
  const a = started({ steps: 9900 }, { storage })
  a.advance(1000)
  a.feed(state({ steps: 10_100 }))
  assert.deepEqual(a.names(), ["goal"])
  // The page reloads: a new machine, the same storage.
  const b = started({ steps: 10_100 }, { storage })
  b.advance(1000)
  b.feed(state({ steps: 10_400 }))
  b.advance(1000)
  b.feed(state({ steps: 10_400, goal: 10_500, goalMet: false }))
  b.advance(11_000)
  b.feed(state({ steps: 10_400, goal: 10_500, goalMet: false }))
  b.advance(1000)
  b.feed(state({ steps: 10_600, goal: 10_500 }))
  assert.deepEqual(b.names(), [], "goal once per date, whatever happens after")
})

test("review: transitions while unreachable are not caught up on reconnect", () => {
  const h = started({ phase: "connected", belt: "idle", steps: 9000 }, { padBeeps: false })
  h.advance(1000)
  h.feed(state({ phase: "connected", belt: "idle", steps: 9000 }), "unreachable")
  h.advance(30_000)
  // Back: the belt ran, the goal was met and a walk was saved meanwhile.
  h.feed(state({ phase: "connected", belt: "running", speed: 3, steps: 10_500 }), "live")
  h.advance(1000)
  h.feed(state({ phase: "connected", belt: "running", speed: 3, steps: 10_600 }), "live")
  h.advance(3000)
  assert.deepEqual(h.names(), [])
})
