import { useEffect, useRef } from "react"
import { useSonner } from "sonner"

import { useAppState } from "@/lib/live-state"

import { sound } from "./sound"
import { useStateCues } from "./state-cues"

/** The treadmill's and the day's sounds. Mounted in the main window only; renders nothing. */
export function StateSounds() {
  useStateCues(useAppState())
  return null
}

/**
 * `nope` for every error toast, in both pages: one place for the ~15 sites that report a failure. A failure that
 * raises two toasts is heard once (nope's 1 s gap). Renders nothing.
 */
export function ErrorSounds() {
  const { toasts } = useSonner()
  const seen = useRef(new Set<string | number>())
  useEffect(() => {
    for (const t of toasts) {
      if (seen.current.has(t.id)) continue
      seen.current.add(t.id)
      if (t.type === "error") sound.play("nope")
    }
    // A toast with a fixed id (the refused speed) is updated in place while it shows, and heard once; shown again
    // after it went away, it is a new failure and is heard again.
    const showing = new Set(toasts.map((t) => t.id))
    for (const id of seen.current) if (!showing.has(id)) seen.current.delete(id)
  }, [toasts])
  return null
}
