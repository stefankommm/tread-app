import { useEffect, useRef } from "react"

const AXIS_LOCK_PX = 10
/** The shortest swipe that pages: this, or a fifth of the container's width when that is more. */
const TRIGGER_DISTANCE_PX = 60
const TRIGGER_WIDTH_SHARE = 0.2
/**
 * Touches that start this close to a screen edge are the system's (iOS
 * Safari's back/forward edge swipe, Android's back gesture), not ours.
 */
const EDGE_EXCLUSION_PX = 24
/** How far the content follows the finger while a page swipe is under way. */
const FOLLOW_RATIO = 0.4

/**
 * Touch-only swipe-to-navigate for a scrollable container: the calendar's
 * month grid. Native touch events via a ref, not React's onTouchMove prop:
 * React attaches touch listeners as passive, so preventDefault() inside a
 * JSX handler is a no-op (and warns).
 *
 * Only a clearly sideways drag pages (MSC-13): the axis locks to x when the
 * finger has moved more than twice as far sideways as down (under ~27°), so a
 * thumb scrolling the grid at an angle scrolls; it must travel 60px or a
 * fifth of the width, whichever is more; and touches starting in the screen's
 * edge strips are left to the browser's own back gesture. While a page swipe
 * is under way the content follows the finger (damped), so it can be seen
 * and abandoned: let go short of the distance and it springs back. A
 * cancelled touch (a call, a system gesture) resets everything.
 *
 * The Gantt doesn't use it (since ca70d8b): on a phone a sideways drag pans
 * its 24-hour track (the day labels stay put, sticky), and its pager steps
 * the weeks. Should a container that also scrolls horizontally take it
 * again, a swipe only counts as page navigation once it pulls past an edge
 * already reached — otherwise it's left alone to pan the content, same as
 * any native paged scroll view.
 */
export function useHorizontalSwipe<T extends HTMLElement>({
  onSwipeLeft,
  onSwipeRight,
}: {
  /** Finger dragged left — advance forward (next month/week). */
  onSwipeLeft: () => void
  /** Finger dragged right — go back (previous month/week). */
  onSwipeRight: () => void
}) {
  const ref = useRef<T>(null)
  const handlers = useRef({ onSwipeLeft, onSwipeRight })
  useEffect(() => {
    handlers.current = { onSwipeLeft, onSwipeRight }
  })

  useEffect(() => {
    const el = ref.current
    if (!el) return

    let startX = 0
    let startY = 0
    let axis: "x" | "y" | null = null
    let pageGesture = false
    let ignored = false
    const reducedMotion = window.matchMedia?.("(prefers-reduced-motion: reduce)")

    const atLeftEdge = () => el.scrollLeft <= 0
    const atRightEdge = () => el.scrollLeft >= el.scrollWidth - el.clientWidth - 1

    const follow = (dx: number) => {
      if (reducedMotion?.matches) return
      el.style.transition = "none"
      el.style.transform = `translateX(${dx * FOLLOW_RATIO}px)`
    }
    const settle = () => {
      if (!el.style.transform) return
      el.style.transition = reducedMotion?.matches ? "" : "transform 180ms ease-out"
      el.style.transform = ""
    }
    const reset = () => {
      settle()
      axis = null
      pageGesture = false
      ignored = false
    }

    const onTouchStart = (e: TouchEvent) => {
      const t = e.touches[0]
      startX = t.clientX
      startY = t.clientY
      axis = null
      pageGesture = false
      // A second finger (a pinch) or a touch in an edge strip: not a swipe.
      ignored = e.touches.length > 1
        || startX < EDGE_EXCLUSION_PX
        || startX > window.innerWidth - EDGE_EXCLUSION_PX
    }

    const onTouchMove = (e: TouchEvent) => {
      if (ignored) return
      if (e.touches.length > 1) {
        reset()
        ignored = true
        return
      }
      const t = e.touches[0]
      const dx = t.clientX - startX
      const dy = t.clientY - startY

      if (axis === null) {
        if (Math.abs(dx) < AXIS_LOCK_PX && Math.abs(dy) < AXIS_LOCK_PX) return
        axis = Math.abs(dx) > 2 * Math.abs(dy) ? "x" : "y"
        if (axis === "x") {
          const scrollable = el.scrollWidth > el.clientWidth + 1
          pageGesture = !scrollable || (dx > 0 ? atLeftEdge() : atRightEdge())
        }
      }
      if (axis === "x" && pageGesture) {
        e.preventDefault()
        follow(dx)
      }
    }

    const onTouchEnd = (e: TouchEvent) => {
      if (!ignored && axis === "x" && pageGesture) {
        const t = e.changedTouches[0]
        const dx = t.clientX - startX
        const distance = Math.max(TRIGGER_DISTANCE_PX, el.clientWidth * TRIGGER_WIDTH_SHARE)
        if (Math.abs(dx) >= distance) {
          if (dx > 0) handlers.current.onSwipeRight()
          else handlers.current.onSwipeLeft()
        }
      }
      // Paged or not, the content goes back into place: the next period
      // slides in from where the finger left it, an abandoned swipe springs back.
      reset()
    }

    el.addEventListener("touchstart", onTouchStart, { passive: true })
    el.addEventListener("touchmove", onTouchMove, { passive: false })
    el.addEventListener("touchend", onTouchEnd, { passive: true })
    el.addEventListener("touchcancel", reset, { passive: true })
    return () => {
      el.removeEventListener("touchstart", onTouchStart)
      el.removeEventListener("touchmove", onTouchMove)
      el.removeEventListener("touchend", onTouchEnd)
      el.removeEventListener("touchcancel", reset)
      el.style.transition = ""
      el.style.transform = ""
    }
  }, [])

  return ref
}
