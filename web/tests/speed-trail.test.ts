// What a paused belt shows as its speed (speed-trail.ts): the speed walked, not the slow-down's last reading.
import assert from "node:assert/strict"
import { test } from "node:test"

import { heldSpeed } from "../src/lib/speed-trail.ts"

test("a pause after walking at 4.9 holds 4.9, not the slow-down's 1.3", () => {
  assert.equal(heldSpeed([1, 3, 4.9, 4.9, 4.9, 3.6, 2.2, 1.3, 0, 0]), 4.9)
})

test("a speed changed earlier in the walk is not taken for the one walked last", () => {
  assert.equal(heldSpeed([5, 5, 4, 3, 3, 3, 2, 1, 0]), 3)
})

test("nothing moving yet holds nothing", () => {
  assert.equal(heldSpeed([]), null)
  assert.equal(heldSpeed([0, 0]), null)
})

test("a belt still walking holds what it walks at", () => {
  assert.equal(heldSpeed([2, 2.5, 2.5]), 2.5)
})
