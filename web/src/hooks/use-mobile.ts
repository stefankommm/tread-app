"use client"

import * as React from "react"

const MOBILE_BREAKPOINT = 768
// Tailwind's `xl`. Layouts that switch panels at `xl:` must gate their
// mobile fallbacks on this, not on MOBILE_BREAKPOINT — otherwise tablets
// and small laptops (768–1279px) fall between the two and get neither.
// Used to be `lg` (1024) — the event detail page's 3-column split (sidebar +
// detail + day list) needs more like 1280px to give the detail column
// (the one actually being edited) enough room; below that it stayed
// technically "desktop" but squeezed the detail pane down to a sliver.
const XL_BREAKPOINT = 1280

// useSyncExternalStore: the value is correct on the FIRST render (no
// false-then-true flicker, so callers can use it in state initialisers)
// and React re-renders exactly when the media query flips.
function useBelowWidth(breakpoint: number) {
  const subscribe = React.useCallback((onChange: () => void) => {
    const mql = window.matchMedia(`(max-width: ${breakpoint - 1}px)`)
    mql.addEventListener("change", onChange)
    return () => mql.removeEventListener("change", onChange)
  }, [breakpoint])
  return React.useSyncExternalStore(
    subscribe,
    () => window.innerWidth < breakpoint,
    () => false, // server / first paint without a window
  )
}

// Hook poskytovaný Shadcn/ui knižnicou pre detekciu, či je web zobrazovaný na mobile.
export function useIsMobile() {
  return useBelowWidth(MOBILE_BREAKPOINT)
}

/** True below Tailwind's `xl` — pairs with `xl:` layout switches. */
export function useIsBelowXl() {
  return useBelowWidth(XL_BREAKPOINT)
}
