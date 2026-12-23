// When the AudioContext is made and woken (wake.ts): at load in Tread's shell, at the first press in a browser,
// never with sounds Off, and nothing sounding as the page opens.
import assert from "node:assert/strict"
import { test } from "node:test"

import type { SoundLevel } from "../src/lib/sound/settings.ts"
import { createWaker, LOAD_SETTLE_MS } from "../src/lib/sound/wake.ts"

class FakeEngine {
  context: { state: string } | null = null
  made = 0
  resumes = 0
  closes = 0
  create() {
    this.made++
    this.context = { state: "suspended" }
    return this.context
  }
  resume() {
    this.resumes++
    if (this.context) this.context.state = "running"
  }
  close() {
    this.closes++
    this.context = null
  }
}

function setup({ shell, level = "all" as SoundLevel }: { shell: boolean; level?: SoundLevel }) {
  const engine = new FakeEngine()
  const clock = { now: 1000, level }
  const waker = createWaker(engine, { shell, level: () => clock.level, now: () => clock.now })
  return { engine, clock, waker }
}

test("in the shell the context is made and started at load, with no press", () => {
  const { engine, waker } = setup({ shell: true })
  waker.load()
  assert.equal(engine.made, 1)
  assert.equal(engine.context?.state, "running")
})

test("in a browser nothing is made at load; the first click makes it and later presses only resume", () => {
  const { engine, waker } = setup({ shell: false })
  waker.load()
  assert.equal(engine.context, null)
  waker.press(null)
  assert.equal(engine.made, 1)
  assert.equal(engine.context?.state, "running")
  engine.context!.state = "suspended"
  waker.press({ key: "w" })
  assert.equal(engine.made, 1)
  assert.equal(engine.context?.state, "running")
})

test("Escape and shortcuts are no user activation: they make no context", () => {
  const { engine, waker } = setup({ shell: false })
  waker.press({ key: "Escape" })
  waker.press({ key: "k", metaKey: true })
  waker.press({ key: "k", ctrlKey: true })
  assert.equal(engine.made, 0)
})

test("sounds Off means no context at all: not at load, not on a press, not when shown", () => {
  const { engine, waker } = setup({ shell: true, level: "off" })
  waker.load()
  waker.press(null)
  waker.shown()
  waker.settings()
  assert.equal(engine.made, 0)
  assert.equal(engine.context, null)
})

test("turning sounds Off closes the context; on again in the shell makes it again at once, in a browser at the next press", () => {
  const shell = setup({ shell: true })
  shell.waker.load()
  shell.clock.level = "off"
  shell.waker.settings()
  assert.equal(shell.engine.context, null)
  assert.equal(shell.engine.closes, 1)
  shell.clock.level = "essential"
  shell.waker.settings()
  assert.equal(shell.engine.made, 2)
  assert.equal(shell.engine.context?.state, "running")

  const browser = setup({ shell: false })
  browser.waker.press(null)
  browser.clock.level = "off"
  browser.waker.settings()
  browser.clock.level = "all"
  browser.waker.settings()
  assert.equal(browser.engine.context, null)
  browser.waker.press(null)
  assert.equal(browser.engine.made, 2)
})

test("a volume change in the shell does not make a second context", () => {
  const { engine, waker } = setup({ shell: true })
  waker.load()
  waker.settings()
  waker.settings()
  assert.equal(engine.made, 1)
})

test("shown again: the shell wakes (and makes) the context; a browser only resumes one it has", () => {
  const shell = setup({ shell: true })
  shell.waker.load()
  shell.engine.context!.state = "suspended"
  shell.waker.shown()
  assert.equal(shell.engine.context?.state, "running")

  const browser = setup({ shell: false })
  browser.waker.shown()
  assert.equal(browser.engine.made, 0)
  browser.waker.press(null)
  browser.engine.context!.state = "suspended"
  browser.waker.shown()
  assert.equal(browser.engine.context?.state, "running")
})

test("nothing sounds at load: until the page settled or a press, only the sound check's previews play", () => {
  const { clock, waker } = setup({ shell: true })
  waker.load()
  assert.equal(waker.mayPlay("state"), false)
  assert.equal(waker.mayPlay("user"), false)
  assert.equal(waker.mayPlay("preview"), true)
  clock.now += LOAD_SETTLE_MS - 1
  assert.equal(waker.mayPlay("state"), false)
  clock.now += 1
  assert.equal(waker.mayPlay("state"), true)
  assert.equal(waker.mayPlay("user"), true)
})

test("a press before the page settled lets its own answer through at once", () => {
  const { waker } = setup({ shell: false })
  waker.press({ key: "2" })
  assert.equal(waker.mayPlay("user"), true)
})

test("a context that throws when made is reported, not raised", () => {
  const errors: unknown[] = []
  const engine = {
    context: null,
    create() {
      throw new Error("no audio")
    },
    resume() {},
    close() {},
  }
  const waker = createWaker(engine, { shell: true, level: () => "all", now: () => 0, report: (e) => errors.push(e) })
  assert.doesNotThrow(() => waker.load())
  assert.equal(errors.length, 1)
})
