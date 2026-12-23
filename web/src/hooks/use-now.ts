import { useSyncExternalStore } from "react"

import { dayKey } from "@/lib/dates"

/*
 * The one clock for "today" and "now" (VybookujTo's use-now.ts).
 *
 * Why not `new Date()` in render: the React Compiler memoises an expression by the reactive values it reads, and
 * `new Date()` reads none, so it is computed once per mount and reused for ever. A window left open overnight kept
 * yesterday as "today". Reading time through these hooks makes it a real input, and re-renders only what uses it.
 *
 * One timer, aligned to the minute, shared by every subscriber and running only while something is subscribed.
 */

const MINUTE = 60_000

const listeners = new Set<() => void>()
let timer: ReturnType<typeof setTimeout> | undefined

/** The current minute (its start) as epoch milliseconds: the clock's snapshot. */
export function currentMinute(): number {
  return Math.floor(Date.now() / MINUTE) * MINUTE
}

function notify() {
  for (const listener of listeners) listener()
}

function arm() {
  // Just past the next minute boundary: a timer that fired a hair early would still see the old minute and leave
  // every reader stale for another one.
  timer = setTimeout(() => {
    notify()
    arm()
  }, MINUTE - (Date.now() % MINUTE) + 20)
}

function onVisibilityChange() {
  if (document.visibilityState !== "visible") return
  // A hidden window's timers are throttled (a laptop's sleep stalls them too): catch up the moment it is looked at.
  notify()
  clearTimeout(timer)
  arm()
}

function subscribeToClock(listener: () => void): () => void {
  listeners.add(listener)
  if (listeners.size === 1) {
    arm()
    document.addEventListener("visibilitychange", onVisibilityChange)
  }
  return () => {
    listeners.delete(listener)
    if (listeners.size > 0) return
    clearTimeout(timer)
    timer = undefined
    document.removeEventListener("visibilitychange", onVisibilityChange)
  }
}

/**
 * The current time to the minute, as epoch milliseconds (wrap it: `new Date(now)`). Re-renders its component every
 * minute, so call it in the small component that draws the time (a now-line, "5 min ago"), not in a page.
 */
export function useNow(): number {
  return useSyncExternalStore(subscribeToClock, currentMinute)
}

/** Whether an instant (epoch ms) has passed, to the minute; false for null. Re-renders only when the answer flips. */
export function useHasPassed(instant: number | null): boolean {
  return useSyncExternalStore(subscribeToClock, () => instant !== null && currentMinute() >= instant)
}

/**
 * Today on this Mac as "YYYY-MM-DD". Re-renders only when the date changes, so a page can use it for anything
 * "as of today" (which month is current, which days are in the future) without a render per minute.
 */
export function useTodayKey(): string {
  return useSyncExternalStore(subscribeToClock, () => dayKey(new Date(currentMinute())))
}
