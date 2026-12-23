/**
 * Stops the macOS alert sound ("funk") on key presses.
 *
 * Why this exists: a WKWebView hands every keydown the page did not preventDefault() back to AppKit, which looks for
 * a responder (interpretKeyEvents:, noResponderFor:, cancelOperation:), finds none and beeps. So pressing M or W in
 * the calendar beeped although the page had acted on it, and so did any plain letter, Escape with nothing to close,
 * Enter on nothing, an arrow at the end of a list. The page's own handlers consume the keys they own (even when the
 * key changes nothing); this catch-all consumes the rest, last, on window in the bubble phase.
 *
 * Left alone, always: typing and IME composition in a field, Tab, anything with Cmd or Ctrl (the system's and the
 * menus'; an unbound Cmd shortcut beeping is ordinary macOS), Space and Enter on a focused control, arrows inside a
 * widget that owns them, and keys that scroll something that can still scroll. It never plays a sound.
 */

import { TEXT_INPUT } from "@/lib/hotkeys"

export type ScrollDirection = "up" | "down" | "left" | "right"

/** What the rule needs to know about the page around a key press; asked lazily, only when it matters. */
export interface KeyContext {
  editable(): boolean
  /** The target is, or is inside, a button, link, checkbox, … (it answers Space and Enter itself). */
  control(): boolean
  /** The target is inside a widget that owns the arrows (slider, radio group, tab list, menu, grid, …). */
  widget(): boolean
  /** The scroll container around the focus can still move this way. */
  canScroll(direction: ScrollDirection): boolean
}

export type KeyFacts = Pick<KeyboardEvent, "key" | "defaultPrevented" | "isComposing" | "keyCode" | "metaKey" | "ctrlKey" | "shiftKey">

const PASS_KEYS = new Set(["Tab", "Shift", "Alt", "Meta", "Control", "CapsLock", "Fn", "FnLock"])
const NAV_KEYS: Record<string, ScrollDirection> = {
  ArrowUp: "up",
  PageUp: "up",
  Home: "up",
  ArrowDown: "down",
  PageDown: "down",
  End: "down",
  ArrowLeft: "left",
  ArrowRight: "right",
}

/** True when the key press must be consumed so the web view does not hand it back to AppKit. */
export function shouldConsume(event: KeyFacts, page: KeyContext): boolean {
  if (event.defaultPrevented) return false
  if (event.isComposing || event.keyCode === 229 || event.key === "Process") return false
  if (event.metaKey || event.ctrlKey) return false
  if (page.editable()) return false
  if (PASS_KEYS.has(event.key)) return false
  if ((event.key === " " || event.key === "Enter") && page.control()) return false
  const direction = NAV_KEYS[event.key]
  if (direction) return !page.widget() && !page.canScroll(direction)
  if (event.key === " ") return !page.canScroll(event.shiftKey ? "up" : "down")
  // Printable keys (with or without Shift or Option), dead keys, Enter on nothing, Escape, Backspace, Delete,
  // F-keys, Insert, Help, Clear: nothing on this page takes them, so AppKit would beep.
  return true
}

const EDITABLE = `${TEXT_INPUT}, textarea, select, [contenteditable]:not([contenteditable=false])`
const CONTROL =
  "button, a[href], summary, input[type=checkbox], input[type=radio], [role=button], [role=checkbox], [role=switch], [role=radio], [role=menuitem], [role=option], [role=tab]"
// Base UI's slider is a [role=group] around a range input, without role=slider.
const WIDGET =
  "[role=slider], [data-slot=slider], input[type=range], [role=radiogroup], [role=tablist], [role=menu], [role=menubar], [role=listbox], [role=grid], [role=tree], [data-slot=toggle-group]"

function scrollContainer(from: Element | null, direction: ScrollDirection): Element | null {
  const vertical = direction === "up" || direction === "down"
  for (let el = from; el; el = el.parentElement) {
    const overflow = getComputedStyle(el)[vertical ? "overflowY" : "overflowX"]
    const room = vertical ? el.scrollHeight > el.clientHeight : el.scrollWidth > el.clientWidth
    if ((overflow === "auto" || overflow === "scroll") && room) return el
  }
  return document.scrollingElement
}

function canScroll(target: Element | null, direction: ScrollDirection): boolean {
  const active = document.activeElement
  const el = scrollContainer(active && active !== document.body ? active : target, direction)
  if (!el) return false
  switch (direction) {
    case "up":
      return el.scrollTop > 0
    case "down":
      return el.scrollTop + el.clientHeight < el.scrollHeight - 1
    case "left":
      return el.scrollLeft > 0
    case "right":
      return el.scrollLeft + el.clientWidth < el.scrollWidth - 1
  }
}

/** Installs the catch-all, from main.tsx in both views. It runs after the app's handlers, which listen on document. */
export function consumeUnhandledKeys() {
  window.addEventListener("keydown", (event) => {
    const target = event.target instanceof Element ? event.target : null
    const page: KeyContext = {
      editable: () => !!target && ((target as HTMLElement).isContentEditable || !!target.closest(EDITABLE)),
      control: () => !!target?.closest(CONTROL),
      widget: () => !!target?.closest(WIDGET),
      canScroll: (direction) => canScroll(target, direction),
    }
    if (shouldConsume(event, page)) event.preventDefault()
  })
}
