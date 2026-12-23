/**
 * The page's side of the native shell (src/Tread.App with Photino).
 *
 * The main window is opened as /?shell=desktop: it has no title bar, so the page says where the window can be
 * dragged (elements inside [data-drag-region]). It tells the native side the rectangles up front
 * ("tread:window:regions", below): a native view over the page then takes a press there and moves the window with
 * the real mouse event, with no round trip. A press the native side did not take (the rectangles were a moment
 * old) still reaches the page, which then asks for the drag itself ("window:drag", "window:zoom"). The native side
 * tells the page about full screen ("tread:fullscreen") and, in the menu bar popover, whether it is shown
 * ("tread:popover"). In a plain browser none of this does anything.
 */

/** Messages the page sends to the native side. */
export type NativeMessage = "window:drag" | "window:zoom" | `tread:window:regions ${string}`

export const isDesktopShell = new URLSearchParams(location.search).get("shell") === "desktop"
export const isMiniView = new URLSearchParams(location.search).get("view") === "mini"
/** Inside Tread's own window or menu bar popover (not a browser): the popover's host sets
 * `window.__treadPopoverVisible` at document start, before any of the page's scripts run (PopoverPage.cs). */
export const isNativeShell = isDesktopShell || (isMiniView && "__treadPopoverVisible" in window)

export function sendNative(message: NativeMessage) {
  window.external?.sendMessage?.(message)
}

// Inside a drag region these still behave as controls: a press on them must not start a window drag.
const INTERACTIVE = "button, a, input, select, textarea, [role=button], [data-no-drag]"

function dragTarget(event: MouseEvent): boolean {
  if (event.button !== 0 || event.metaKey || event.ctrlKey || event.altKey || event.shiftKey) return false
  const target = event.target
  if (!(target instanceof Element)) return false
  return !!target.closest("[data-drag-region]") && !target.closest(INTERACTIVE)
}

type Rect = [x: number, y: number, width: number, height: number]

const rect = (element: Element): Rect | null => {
  const r = element.getBoundingClientRect()
  const round = (v: number) => Math.round(v * 10) / 10
  return r.width > 0 && r.height > 0 ? [round(r.x), round(r.y), round(r.width), round(r.height)] : null
}

// What floats over the page (menus, popovers, tooltips: Base UI puts them in portals outside #root) takes its own
// clicks, even over a header.
const FLOATING = "body > :not(#root) :is([role=menu], [role=listbox], [role=tooltip], [data-slot$=-content], [data-slot$=-popup])"
// A dialog or sheet covers the page with its backdrop: a press anywhere there closes it, so nothing drags then.
const MODAL = "[role=dialog], [role=alertdialog]"

/** The drag rectangles and, inside them, the ones that stay the page's own, in CSS pixels from the window's top left. */
function dragRegions(): { drag: Rect[]; noDrag: Rect[] } {
  if (document.querySelector(MODAL)) return { drag: [], noDrag: [] }
  const regions = [...document.querySelectorAll("[data-drag-region]")]
  const drag = regions.map(rect).filter((r) => r !== null)
  const inside = regions.flatMap((region) => [...region.querySelectorAll(INTERACTIVE)])
  const noDrag = [...inside, ...document.querySelectorAll(FLOATING)].map(rect).filter((r) => r !== null)
  return { drag, noDrag }
}

/**
 * Keeps the native side's drag rectangles in step with the page: on load, on resize, on a route change, and whenever
 * the layout may have moved (anything added or removed, a class changed, an animation or transition ended). Changes
 * are gathered into one message per frame, and only a real difference is sent.
 */
function reportDragRegions() {
  let last = ""
  let queued = false
  const send = () => {
    queued = false
    const message = JSON.stringify(dragRegions())
    if (message === last) return
    last = message
    sendNative(`tread:window:regions ${message}`)
  }
  const schedule = () => {
    if (queued) return
    queued = true
    requestAnimationFrame(send)
  }
  new ResizeObserver(schedule).observe(document.documentElement)
  new MutationObserver(schedule).observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ["class", "style", "hidden"] })
  for (const event of ["resize", "hashchange", "popstate", "tread:fullscreen"]) window.addEventListener(event, schedule)
  for (const event of ["animationend", "transitionend"]) document.addEventListener(event, schedule, true)
  schedule()
}

/** Wires the drag regions and the full-screen class. Called once from main.tsx, in the desktop shell only. */
export function installDesktopShell() {
  // Photino's channel; without it (a browser opened with ?shell=desktop) there is nobody to tell.
  if (typeof window.external?.sendMessage === "function") {
    if (document.body) reportDragRegions()
    else document.addEventListener("DOMContentLoaded", reportDragRegions, { once: true })
  }
  document.addEventListener("mousedown", (event) => {
    if (dragTarget(event)) sendNative("window:drag")
  })
  document.addEventListener("dblclick", (event) => {
    if (dragTarget(event)) sendNative("window:zoom")
  })
  window.addEventListener("tread:fullscreen", (event) => {
    const on = (event as CustomEvent<{ on?: boolean }>).detail?.on === true
    document.documentElement.classList.toggle("fullscreen", on)
  })
}

/**
 * Calls `onChange(visible)` whenever the native side shows or hides the menu bar popover. Returns the unsubscribe.
 * The popover counts as visible until told otherwise.
 */
export function onPopoverVisibility(onChange: (visible: boolean) => void): () => void {
  const listener = (event: Event) => onChange((event as CustomEvent<{ visible?: boolean }>).detail?.visible !== false)
  window.addEventListener("tread:popover", listener)
  return () => window.removeEventListener("tread:popover", listener)
}
