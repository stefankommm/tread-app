// Guard for single-key shortcuts (VybookujTo's lib/hotkeys.ts): true when the key press belongs to something else,
// a text field or an overlay (dialog, menu, popover) that owns focus.

// Inputs that take typing. A range (Base UI's slider thumb), a checkbox, a radio or a button input does not: with
// one focused, the page's keys still work (and Space, 1–5 or T do not fall through to AppKit's beep).
export const TEXT_INPUT = "input:not([type=range], [type=checkbox], [type=radio], [type=button], [type=submit], [type=reset], [type=color], [type=file], [type=image], [type=hidden])"
const EDITABLE = `${TEXT_INPUT}, textarea, select, [contenteditable]:not([contenteditable='false'])`
// Overlays trap focus, so a target inside one means it is open. Base UI popups carry these roles.
const OVERLAY = '[role="dialog"], [role="alertdialog"], [role="menu"], [role="listbox"], [aria-modal="true"]'

function isElement(target: EventTarget | null): target is Element {
  return target instanceof Element
}

export function isEditableTarget(target: EventTarget | null): boolean {
  if (!isElement(target)) return false
  return (target as HTMLElement).isContentEditable === true || !!target.closest(EDITABLE)
}

export function isInsideOverlay(target: EventTarget | null): boolean {
  return isElement(target) && !!target.closest(OVERLAY)
}

/** True when a shortcut must not fire: modifier combos, typing, open overlays. */
export function isShortcutBlocked(event: Pick<KeyboardEvent, "target" | "metaKey" | "ctrlKey" | "altKey">): boolean {
  // Cmd/Ctrl+arrow is the browser's Back/Forward; Cmd+1..5 belongs to the app menu if there ever is one.
  if (event.metaKey || event.ctrlKey || event.altKey) return true
  return isEditableTarget(event.target) || isInsideOverlay(event.target)
}

/**
 * A shortcut key by its character, or by its place on the keyboard when the layout gives no Latin character there
 * (a Czech number row sends + ě š č ř; a Russian layout sends Cyrillic letters). A Latin character is trusted as
 * typed, so on AZERTY the W key is the one labelled W.
 */
export function isKey(event: Pick<KeyboardEvent, "key" | "code">, key: string, code: string): boolean {
  if (event.key.toLowerCase() === key.toLowerCase()) return true
  return !/^[a-z0-9[\]]$/i.test(event.key) && event.code === code
}

/** A shortcut as the UI lists it (a tooltip, the help line under a view). */
export type Shortcut = { keys: readonly string[]; label: string }

/** The shortcuts that work in every view of the main window. Page keys belong to the pages. */
export const GLOBAL_SHORTCUTS: readonly Shortcut[] = [
  { keys: ["1"], label: "Today" },
  { keys: ["2"], label: "Calendar" },
  { keys: ["3"], label: "Trends" },
  { keys: ["4"], label: "Devices" },
  { keys: ["5"], label: "Settings" },
  { keys: ["T"], label: "Today" },
]

/** Today's keys. */
export const TODAY_SHORTCUTS: readonly Shortcut[] = [
  { keys: ["Space"], label: "Start or pause" },
  { keys: ["↑", "↓"], label: "Faster or slower" },
]
