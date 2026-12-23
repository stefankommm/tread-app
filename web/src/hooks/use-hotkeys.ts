import { useEffect, useRef } from "react"
import { isShortcutBlocked } from "@/lib/hotkeys"

/**
 * Page-level keyboard shortcuts. The handler only runs for presses that pass
 * isShortcutBlocked (no modifiers, not typing, no overlay open) and always
 * sees the latest closure, so the listener is bound once.
 */
export function useHotkeys(
  handler: (event: KeyboardEvent) => void,
  { target = "document", ignoreRepeat = false }: { target?: "document" | "window"; ignoreRepeat?: boolean } = {},
) {
  const handlerRef = useRef(handler)
  useEffect(() => { handlerRef.current = handler })

  useEffect(() => {
    const el: Document | Window = target === "window" ? window : document
    const onKeyDown = (event: Event) => {
      const e = event as KeyboardEvent
      if (ignoreRepeat && e.repeat) return
      if (isShortcutBlocked(e)) return
      handlerRef.current(e)
    }
    el.addEventListener("keydown", onKeyDown)
    return () => el.removeEventListener("keydown", onKeyDown)
  }, [target, ignoreRepeat])
}
