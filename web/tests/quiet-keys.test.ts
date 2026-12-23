// The keyboard rule (sound spec 2.1 A3): which key presses the catch-all consumes so AppKit never beeps.
import assert from "node:assert/strict"
import { test } from "node:test"

import { shouldConsume, type KeyContext, type KeyFacts } from "../src/lib/sound/quiet-keys.ts"

const press = (key: string, extra: Partial<KeyFacts> = {}): KeyFacts => ({
  key,
  defaultPrevented: false,
  isComposing: false,
  keyCode: 0,
  metaKey: false,
  ctrlKey: false,
  shiftKey: false,
  ...extra,
})
const page = (over: Partial<{ editable: boolean; control: boolean; widget: boolean; scroll: string[] }> = {}): KeyContext => ({
  editable: () => over.editable ?? false,
  control: () => over.control ?? false,
  widget: () => over.widget ?? false,
  canScroll: (d) => (over.scroll ?? []).includes(d),
})

test("plain keys outside a field are consumed, with Shift and Option too", () => {
  for (const key of ["m", "W", "t", "q", "[", "]", "-", "=", ";", "'", ",", ".", "/", "é", "Dead", "Escape", "Backspace", "Delete", "F5", "F12", "Insert", "Unidentified"])
    assert.equal(shouldConsume(press(key), page()), true, key)
  assert.equal(shouldConsume(press("M", { shiftKey: true }), page()), true)
})

test("typing, IME, Tab and Cmd / Ctrl are never touched", () => {
  assert.equal(shouldConsume(press("m"), page({ editable: true })), false)
  assert.equal(shouldConsume(press("Escape"), page({ editable: true })), false)
  assert.equal(shouldConsume(press("a", { isComposing: true }), page()), false)
  assert.equal(shouldConsume(press("a", { keyCode: 229 }), page()), false)
  assert.equal(shouldConsume(press("Process"), page()), false)
  assert.equal(shouldConsume(press("Tab"), page()), false)
  assert.equal(shouldConsume(press("Tab", { shiftKey: true }), page()), false)
  assert.equal(shouldConsume(press("q", { metaKey: true }), page()), false)
  assert.equal(shouldConsume(press("w", { ctrlKey: true }), page()), false)
  assert.equal(shouldConsume(press("Shift"), page()), false)
})

test("a key the app already consumed is left alone", () => {
  assert.equal(shouldConsume(press("w", { defaultPrevented: true }), page()), false)
})

test("Space and Enter: a focused control answers them; on nothing they are consumed", () => {
  assert.equal(shouldConsume(press(" "), page({ control: true })), false)
  assert.equal(shouldConsume(press("Enter"), page({ control: true })), false)
  assert.equal(shouldConsume(press("Enter"), page()), true)
  assert.equal(shouldConsume(press(" "), page()), true)
})

test("Space scrolls what can still scroll, Shift+Space upwards", () => {
  assert.equal(shouldConsume(press(" "), page({ scroll: ["down"] })), false)
  assert.equal(shouldConsume(press(" ", { shiftKey: true }), page({ scroll: ["down"] })), true)
  assert.equal(shouldConsume(press(" ", { shiftKey: true }), page({ scroll: ["up"] })), false)
})

test("arrows and paging keys: the widget's, a scroll that can move, otherwise consumed at the edge", () => {
  assert.equal(shouldConsume(press("ArrowLeft"), page({ widget: true })), false)
  assert.equal(shouldConsume(press("ArrowDown"), page({ scroll: ["down"] })), false)
  assert.equal(shouldConsume(press("ArrowDown"), page({ scroll: ["up"] })), true)
  assert.equal(shouldConsume(press("PageUp"), page({ scroll: ["up"] })), false)
  assert.equal(shouldConsume(press("End"), page()), true)
  assert.equal(shouldConsume(press("ArrowRight"), page({ scroll: ["right"] })), false)
})
