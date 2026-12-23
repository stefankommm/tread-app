import { useSyncExternalStore } from "react"

/*
 * Reactive media queries for the input device, as opposed to the screen
 * width (use-mobile.ts). Pointer and width are independent: a phone held
 * sideways is 844px wide (desktop by width) but still a finger, and a laptop
 * with a touchscreen is wide and usually a mouse.
 *
 *   useCoarsePointer()  primary pointer is a finger: `(pointer: coarse)`.
 *                       Bigger targets, no autofocus that raises a keyboard,
 *                       tap instead of hover.
 *   useNoHover()        primary pointer can't hover: `(hover: none)`. A
 *                       tooltip never opens, so confirmations and reasons
 *                       need another path (toast, Toggletip, visible text).
 *
 * In CSS prefer Tailwind's own `pointer-coarse:` / `pointer-fine:` variants;
 * these hooks are for behaviour (which component to render, whether to focus).
 *
 * useSyncExternalStore: correct on the first render (no flicker) and
 * re-renders exactly when the query flips (a tablet docking a mouse).
 * Without matchMedia (jsdom, SSR) every query reads false: the desktop path.
 */

const subscribers = new Map<string, (onChange: () => void) => () => void>()

function subscribeTo(query: string) {
  let subscribe = subscribers.get(query)
  if (!subscribe) {
    subscribe = (onChange) => {
      if (typeof window === "undefined" || typeof window.matchMedia !== "function") return () => {}
      const mql = window.matchMedia(query)
      mql.addEventListener("change", onChange)
      return () => mql.removeEventListener("change", onChange)
    }
    subscribers.set(query, subscribe)
  }
  return subscribe
}

function matches(query: string) {
  return typeof window !== "undefined" && typeof window.matchMedia === "function" && window.matchMedia(query).matches
}

/** Any media query, reactive. False where matchMedia doesn't exist. */
export function useMediaQuery(query: string): boolean {
  return useSyncExternalStore(
    subscribeTo(query),
    () => matches(query),
    () => false,
  )
}

export const COARSE_POINTER_QUERY = "(pointer: coarse)"
export const NO_HOVER_QUERY = "(hover: none)"

/** The primary pointer is a finger (phones, tablets). */
export function useCoarsePointer(): boolean {
  return useMediaQuery(COARSE_POINTER_QUERY)
}

/** The primary pointer can't hover, so tooltips never open. */
export function useNoHover(): boolean {
  return useMediaQuery(NO_HOVER_QUERY)
}
