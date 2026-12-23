#!/usr/bin/env node
/**
 * The layout audit: walks the whole app in WebKit (the engine of the app's WKWebView), opens everything that opens,
 * and fails on what the user sees as broken layout:
 *
 *   - an element sticking out of its container's content box (intentional negative margins and sr-only aside),
 *   - a box that scrolls or clips sideways,
 *   - layout shift: an element whose x or width changes when something next to it opens, grows or changes state,
 *   - text clipped without an ellipsis,
 *   - a focus ring cut off by an overflow ancestor,
 *   - page errors.
 *
 * Every state is screenshotted. It runs twice: once with WebKit's overlay scroll bars (a trackpad), once with a
 * 15px scroll bar that is always there and takes room, as macOS draws it with a mouse attached (the user's Mac).
 * Playwright's WebKit cannot switch to the system's classic bars, so a styled ::-webkit-scrollbar stands in for
 * them; WebKit lays a styled bar out like a classic one.
 *
 *   VITE_MOCK=1 pnpm exec vite --port 5881 --strictPort --host 127.0.0.1 &
 *   node scripts/ui-audit.mjs http://127.0.0.1:5881 [--only calendar] [--pass overlay|classic] [--quick]
 *                                                    [--out <dir>] [--workers 4]
 *
 * Nothing reaches the speakers: every page's audio goes through a gain of zero (the graph still runs).
 * Exit code 0 when every state is clean, 1 when anything was found. The report is <out>/report.json.
 */
import { mkdirSync, writeFileSync } from "node:fs"
import { tmpdir } from "node:os"
import { join, resolve } from "node:path"
import { webkit } from "playwright"

const args = process.argv.slice(2)
const flag = (name, fallback) => {
  const i = args.indexOf(`--${name}`)
  return i >= 0 ? args[i + 1] : fallback
}
const BASE = (args.find((a) => /^https?:\/\//.test(a)) ?? "http://127.0.0.1:5741").replace(/\/$/, "")
const ONLY = flag("only", "")
const PASSES = flag("pass", "overlay,classic").split(",")
const QUICK = args.includes("--quick")
// Hundreds of screenshots: outside the project unless asked.
const OUT = resolve(flag("out", join(tmpdir(), "tread-ui-audit")))
const WORKERS = Number(flag("workers", "4"))

const WIDE = { name: "1180x780", width: 1180, height: 780 }
const NARROW = { name: "940x640", width: 940, height: 640 }
const MINI = { name: "360x440", width: 360, height: 440 }
// Tall enough that the pages start out not scrolling: opening something then makes them scroll, which is when a
// classic scroll bar appears and takes its room.
const TALL = { name: "1180x1180", width: 1180, height: 1180 }

// ───────────── What runs inside every page ─────────────

/**
 * Keeps every sound off the speakers: whatever reaches the output goes through a gain of zero first. The same script
 * as src/Tread.App/PageSilence.cs (--no-sound), character for character from `(function silence` on: an
 * OfflineAudioContext (it renders into a buffer, not to the speakers) is left as it is, so the page's offline
 * measurements stay real. SilentPageTests checks that the two stay the same.
 */
const silence = `(function silence() {
  window.__treadSilenced = true
  const Ctor = window.AudioContext || window.webkitAudioContext
  // Offline rendering never reaches the speakers: it is left exactly as it is (a page may measure it).
  const Offline = window.OfflineAudioContext || window.webkitOfflineAudioContext
  if (Ctor) {
    const connect = AudioNode.prototype.connect
    const sinks = new WeakMap()
    AudioNode.prototype.connect = function (target, ...rest) {
      if (target instanceof AudioNode && target === target.context.destination && !(Offline && target.context instanceof Offline)) {
        let sink = sinks.get(target.context)
        if (!sink) {
          sink = target.context.createGain()
          sink.gain.value = 0
          connect.call(sink, target)
          sinks.set(target.context, sink)
        }
        return connect.call(this, sink, ...rest)
      }
      return connect.call(this, target, ...rest)
    }
  }
  // An <audio> element would bypass the graph.
  HTMLMediaElement.prototype.play = function () {
    this.muted = true
    return Promise.resolve()
  }
})()`

/** Classic scroll bars: 15px, always there when a box overflows, taking room. In place before the first layout. */
function classicBars() {
  whenRooted(() => {
  const style = document.createElement("style")
  style.textContent = `
    :where(*):not(.no-scrollbar) { scrollbar-width: auto !important; scrollbar-color: auto !important; }
    ::-webkit-scrollbar { width: 15px; height: 15px; background: #f0f0f0; }
    ::-webkit-scrollbar-thumb { background: #b9b9b9; border-radius: 8px; border: 3px solid #f0f0f0; }
    .dark ::-webkit-scrollbar { background: #2b2b2b; }
    .dark ::-webkit-scrollbar-thumb { background: #6b6b6b; border-color: #2b2b2b; }
    .no-scrollbar::-webkit-scrollbar { display: none; }`
  document.documentElement.append(style)
  })
  function whenRooted(add) {
    if (document.documentElement) return add()
    new MutationObserver((_, observer) => {
      if (!document.documentElement) return
      observer.disconnect()
      add()
    }).observe(document, { childList: true })
  }
}

/** The menu bar popover's page is see-through over the native material: give the screenshot a material to sit on. */
function miniMaterial() {
  addEventListener("DOMContentLoaded", () => {
    const style = document.createElement("style")
    style.textContent = "html.mini-view { background: #ececec !important } html.mini-view.dark { background: #2c2c2e !important }"
    document.head.append(style)
  })
}

/** The measurements, installed as window.__audit. Plain DOM; no framework knowledge beyond a few slot names. */
function probes() {
  const px = (v) => parseFloat(v) || 0
  const label = (e) => {
    const id = e.id ? `#${e.id}` : ""
    const aria = e.getAttribute("aria-label") ? `[aria-label="${e.getAttribute("aria-label").slice(0, 40)}"]` : ""
    const slot = e.dataset?.slot ? `[data-slot=${e.dataset.slot}]` : ""
    const cls = typeof e.className === "string" ? "." + e.className.trim().split(/\s+/).slice(0, 5).join(".") : ""
    const text = (e.textContent || "").trim().replace(/\s+/g, " ").slice(0, 32)
    return `${e.tagName.toLowerCase()}${id}${slot}${aria}${aria || id ? "" : cls}${text ? ` "${text}"` : ""}`
  }
  const visible = (e) => {
    if (!e.isConnected) return false
    const r = e.getBoundingClientRect()
    if (r.width === 0 && r.height === 0) return false
    const cs = getComputedStyle(e)
    return cs.visibility !== "hidden" && cs.display !== "none" && cs.opacity !== "0"
  }
  const hiddenByAncestor = (e) => {
    for (let a = e; a; a = a.parentElement) {
      const cs = getComputedStyle(a)
      if (cs.display === "none" || cs.visibility === "hidden" || cs.opacity === "0") return true
    }
    return false
  }
  // Parts of the page that are allowed to scroll sideways by design.
  const SIDEWAYS_OK = "[data-allow-scroll-x], .recharts-wrapper, svg"
  // Parts that move because their value changed: a slider's thumb and range, a switch's thumb.
  const MOVES_BY_DESIGN = "[data-slot^=slider-], [data-slot=switch-thumb], [data-slot=toggle-group-pill]"
  // Screen-reader-only text: the sr-only class, or Base UI's own visually hidden spans (1px, clipped to nothing).
  const srOnly = (e) => !!e.closest(".sr-only") || /inset\(50%\)/.test(e.style?.clipPath ?? "")
  const clipsX = (cs) => cs.overflowX !== "visible"
  const clipsY = (cs) => cs.overflowY !== "visible"
  const ownText = (e) => [...e.childNodes].filter((n) => n.nodeType === 3).map((n) => n.data).join("").trim()

  /** The page's own elements (not popups in portals), with where each sits sideways. */
  function snapshot() {
    const map = new Map()
    const root = document.getElementById("root")
    for (const e of root ? root.querySelectorAll("*") : []) {
      if (e.closest("svg") && e.tagName.toLowerCase() !== "svg") continue
      if (!visible(e) || srOnly(e) || e.closest(MOVES_BY_DESIGN)) continue
      // A pulsing halo or a travelling hatch changes its box all the time: that is its animation, not a shift.
      if (e.getAnimations().some((a) => a.effect?.getComputedTiming().endTime === Infinity)) continue
      const r = e.getBoundingClientRect()
      const cs = getComputedStyle(e)
      const paints = cs.backgroundColor !== "rgba(0, 0, 0, 0)" || cs.backgroundImage !== "none" || cs.boxShadow !== "none" || px(cs.borderLeftWidth) + px(cs.borderRightWidth) > 0
      map.set(e, { x: r.x, w: r.width, text: e.textContent, paints })
    }
    return map
  }

  let before = null
  function mark() {
    before = snapshot()
  }

  /** Elements whose x or width changed since mark(). An element whose own text changed may resize itself, but what
   * sits around it may not move. Reports the outermost of a moving group. */
  function shifts(allow = []) {
    if (!before) return []
    const after = snapshot()
    const moved = new Map()
    for (const [e, a] of before) {
      const b = after.get(e)
      if (!b) continue
      const dx = b.x - a.x
      const dw = b.w - a.w
      if (Math.abs(dx) <= 0.5 && Math.abs(dw) <= 0.5) continue
      // Its own content changed: it may grow or shrink in place, from either edge (a right-aligned number grows left)
      // or around its centre (a centred heading).
      if (a.text !== b.text && (Math.abs(dx) <= 0.5 || Math.abs(b.x + b.w - (a.x + a.w)) <= 0.5 || Math.abs(b.x + b.w / 2 - (a.x + a.w / 2)) <= 0.5)) continue
      // The words after a number that changed ("km/h" after the speed) follow it, as text does, as long as the line
      // they are on still starts where it did. A line that grows leftwards moves its start: that is reported.
      const parent = e.parentElement
      const pa = before.get(parent)
      const pb = after.get(parent)
      if (pa && pb && pa.text !== pb.text && Math.abs(pb.x - pa.x) <= 0.5) continue
      // A box that paints nothing and only changed width shows no change; what it holds is measured by itself.
      if (Math.abs(dx) <= 0.5 && !a.paints) continue
      if (allow.some((s) => e.closest(s))) continue
      moved.set(e, { dx, dw })
    }
    const out = []
    for (const [e, { dx, dw }] of moved) {
      const p = moved.get(e.parentElement)
      if (p && Math.abs(p.dx - dx) <= 0.5 && Math.abs(p.dw - dw) <= 0.5) continue
      if (p && Math.abs(dw) <= 0.5 && Math.abs(dx - p.dx) <= 0.5) continue
      out.push(`shift: ${label(e)} moved x ${dx > 0 ? "+" : ""}${dx.toFixed(1)}px, width ${dw > 0 ? "+" : ""}${dw.toFixed(1)}px`)
    }
    before = null
    return out
  }

  /** The content box of the nearest ancestor that lays its children out, in viewport pixels. */
  function contentBox(p) {
    const r = p.getBoundingClientRect()
    const cs = getComputedStyle(p)
    const barX = p.offsetWidth - p.clientWidth - px(cs.borderLeftWidth) - px(cs.borderRightWidth)
    const barY = p.offsetHeight - p.clientHeight - px(cs.borderTopWidth) - px(cs.borderBottomWidth)
    return {
      left: r.left + px(cs.borderLeftWidth) + px(cs.paddingLeft),
      right: r.right - px(cs.borderRightWidth) - px(cs.paddingRight) - Math.max(0, barX),
      top: r.top + px(cs.borderTopWidth) + px(cs.paddingTop),
      bottom: r.bottom - px(cs.borderBottomWidth) - px(cs.paddingBottom) - Math.max(0, barY),
    }
  }

  function layoutParent(e) {
    let p = e.parentElement
    while (p && getComputedStyle(p).display === "contents") p = p.parentElement
    return p
  }

  function check({ focus = true } = {}) {
    const found = []
    const all = [...document.body.querySelectorAll("*")]
    for (const e of all) {
      if (e.closest("svg") && e.tagName.toLowerCase() !== "svg") continue
      if (srOnly(e) || !visible(e) || hiddenByAncestor(e)) continue
      const cs = getComputedStyle(e)

      // 1. Sticking out of the parent's content box.
      const p = layoutParent(e)
      if (p && p !== document.body && p !== document.documentElement && !e.matches(".recharts-wrapper") && !["absolute", "fixed"].includes(cs.position) && cs.display !== "inline" && cs.transform === "none") {
        const pcs = getComputedStyle(p)
        if (pcs.display !== "inline" && !p.matches(SIDEWAYS_OK) && !(pcs.overflowX !== "visible" && pcs.overflowX !== "clip" && pcs.overflowX !== "hidden")) {
          const box = contentBox(p)
          const r = e.getBoundingClientRect()
          const right = r.right - box.right
          const left = box.left - r.left
          if (right > 1 && px(cs.marginRight) >= 0 && !(pcs.textOverflow === "ellipsis")) found.push(`sticks out: ${label(e)} ${right.toFixed(1)}px past the right of ${label(p)}`)
          if (left > 1 && px(cs.marginLeft) >= 0) found.push(`sticks out: ${label(e)} ${left.toFixed(1)}px past the left of ${label(p)}`)
          // Downwards only where the parent is a fixed-height box that does not scroll: there it overlaps what follows.
          if (pcs.overflowY === "visible" && pcs.height !== "auto" && /^(flex|grid|block)$/.test(pcs.display) && p.style.height === "") {
            const below = r.bottom - box.bottom
            if (below > 1.5 && px(cs.marginBottom) >= 0 && pcs.display !== "block" && !p.matches("[data-slot=scroll-area-content]")) found.push(`sticks out: ${label(e)} ${below.toFixed(1)}px below ${label(p)}`)
          }
        }
      }

      // 2. Scrolling or clipping sideways.
      if (clipsX(cs) && !e.closest(SIDEWAYS_OK) && !["INPUT", "TEXTAREA", "SELECT"].includes(e.tagName)) {
        const extra = e.scrollWidth - e.clientWidth
        if (extra > 1) {
          if (cs.textOverflow === "ellipsis") {
            // 4. An ellipsis is only drawn for inline content: on a flex or grid box the text is cut instead.
            if (/flex|grid/.test(cs.display)) found.push(`clipped without ellipsis: ${label(e)} truncates a ${cs.display} box (${extra}px cut, no ellipsis drawn)`)
          } else if (/auto|scroll/.test(cs.overflowX)) found.push(`scrolls sideways: ${label(e)} by ${extra}px`)
          else if (ownText(e) || [...e.children].some((c) => getComputedStyle(c).display === "inline")) found.push(`clipped without ellipsis: ${label(e)} cuts ${extra}px of its text`)
          else found.push(`clips sideways: ${label(e)} hides ${extra}px of its content`)
        }
      }
      // Text cut at the bottom of a box that does not scroll.
      if (/hidden|clip/.test(cs.overflowY) && cs.webkitLineClamp === "none" && ownText(e) && e.scrollHeight - e.clientHeight > 2)
        found.push(`clipped without ellipsis: ${label(e)} cuts ${e.scrollHeight - e.clientHeight}px of its text at the bottom`)
    }
    // The document itself never scrolls sideways.
    const doc = document.scrollingElement
    if (doc && doc.scrollWidth - doc.clientWidth > 1) found.push(`scrolls sideways: the document by ${doc.scrollWidth - doc.clientWidth}px`)

    if (focus) found.push(...focusRings())
    if (location.hash.startsWith("#/devices")) found.push(...sameNames())
    return [...new Set(found)]
  }

  /** Two visible controls with the same accessible name (a screen reader cannot tell them apart): on Devices, where
   * one treadmill used to appear twice. The name roughly as WebKit computes it. */
  function sameNames() {
    const name = (e) => {
      if (e.getAttribute("aria-label")) return e.getAttribute("aria-label")
      const by = e.getAttribute("aria-labelledby")
      if (by) return by.split(/\s+/).map((id) => document.getElementById(id)?.textContent ?? "").join(" ").trim()
      const label = e.id && document.querySelector(`label[for="${CSS.escape(e.id)}"]`)
      if (label) return label.textContent.trim()
      return (e.textContent || e.getAttribute("title") || "").trim().replace(/\s+/g, " ")
    }
    const seen = new Map()
    for (const e of document.querySelectorAll("#root :is(button, a[href], input, select, textarea, [role=switch], [role=slider], [role=button])")) {
      if (e.type === "file" || e.closest("[aria-hidden=true], [inert]") || srOnly(e) || !visible(e) || hiddenByAncestor(e)) continue
      const n = name(e)
      if (n) seen.set(n, (seen.get(n) ?? 0) + 1)
    }
    return [...seen].filter(([, count]) => count > 1).map(([n, count]) => `same name: ${count} controls are called "${n}"`)
  }

  /** Focuses every visible control as a keyboard would and checks its ring is not cut by an overflow ancestor. */
  function focusRings() {
    const found = []
    const controls = document.querySelectorAll(
      "#root button:not([disabled]), #root a[href], #root input:not([type=hidden]):not([tabindex='-1']), #root select, #root textarea, #root [tabindex='0'], #root [role=slider]",
    )
    const was = document.activeElement
    // The page must not hear these focus moves: a tooltip trigger would open its tooltip and leave it open.
    const deaf = (event) => event.stopImmediatePropagation()
    const kinds = ["focus", "focusin", "blur", "focusout"]
    for (const k of kinds) window.addEventListener(k, deaf, true)
    for (const e of controls) {
      // Controls kept out of the tab order (a number field's steppers) never show a keyboard ring.
      if (srOnly(e) || !visible(e) || hiddenByAncestor(e) || e.closest("[inert]") || e.tabIndex < 0) continue
      e.focus({ preventScroll: true })
      if (document.activeElement !== e) continue
      const cs = getComputedStyle(e)
      let extent = -Infinity
      if (cs.outlineStyle !== "none" && px(cs.outlineWidth) > 0) extent = px(cs.outlineWidth) + px(cs.outlineOffset)
      for (const m of cs.boxShadow.matchAll(/(?:^|,)\s*(?:(?:rgba?|oklch|oklab|color)\([^)]*\)\s*)?(-?[\d.]+)px\s+(-?[\d.]+)px\s+(-?[\d.]+)px\s+(-?[\d.]+)px(?![^,]*inset)/g)) {
        const [x, y, , spread] = m.slice(1).map(Number)
        if (x === 0 && y === 0 && spread > 0) extent = Math.max(extent, spread)
      }
      if (extent <= 0.5) continue
      const r = e.getBoundingClientRect()
      const ring = { left: r.left - extent, right: r.right + extent, top: r.top - extent, bottom: r.bottom + extent }
      for (let a = e.parentElement; a && a !== document.body; a = a.parentElement) {
        const acs = getComputedStyle(a)
        if (!clipsX(acs) && !clipsY(acs)) continue
        const ar = a.getBoundingClientRect()
        const ox = ar.left + px(acs.borderLeftWidth) - a.scrollLeft
        const oy = ar.top + px(acs.borderTopWidth) - a.scrollTop
        const cut = []
        if (clipsX(acs) && ring.left - ox < -0.5) cut.push("left")
        if (clipsX(acs) && ring.right - ox > a.scrollWidth + 0.5) cut.push("right")
        if (clipsY(acs) && ring.top - oy < -0.5) cut.push("top")
        if (clipsY(acs) && ring.bottom - oy > a.scrollHeight + 0.5) cut.push("bottom")
        if (cut.length) {
          found.push(`focus ring cut: ${label(e)} at the ${cut.join(" and ")} by ${label(a)}`)
          break
        }
        // Past a scroller, what lies beyond is the scroller's own business: it brings the focused control into view.
        if (/auto|scroll/.test(acs.overflowX + acs.overflowY)) break
      }
    }
    if (was instanceof HTMLElement && was !== document.body) was.focus({ preventScroll: true })
    else document.activeElement?.blur?.()
    for (const k of kinds) window.removeEventListener(k, deaf, true)
    return found
  }

  /** Waits for finite animations and transitions to finish. */
  async function settle(max = 2500) {
    const end = performance.now() + max
    while (performance.now() < end) {
      const running = document.getAnimations().filter((a) => a.playState === "running" && a.effect?.getComputedTiming().endTime !== Infinity)
      if (!running.length) break
      await new Promise((r) => setTimeout(r, 50))
    }
    await new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r)))
  }

  window.__audit = { mark, shifts, check, settle }
}

// ───────────── The states ─────────────

const SCENARIOS = ["idle", "running", "paused", "disconnected", "connect-fails", "reconnecting", "goal-met", "empty", "bluetooth-off", "unauthorized", "unreachable", "noaccess", "stale", "no-switches", "no-energy"]
const LIVE_VIEWS = [
  ["today", "#/"],
  ["devices", "#/devices"],
]
const HISTORY_VIEWS = [
  ["calendar-month", "#/calendar"],
  ["calendar-week", "#/calendar?view=week"],
  ["calendar-day", `#/calendar?day=${dayKey(-2)}`],
  ["trends", "#/trends"],
  ["settings", "#/settings"],
]

function dayKey(offset = 0) {
  const d = new Date()
  d.setDate(d.getDate() + offset)
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`
}

/** A page at rest: just loaded, nothing opened. */
function resting(name, url, viewports) {
  return { name, url, viewports, steps: [] }
}

const click = (locator) => async (p) => p.locator(locator).first().click()
const role = (r, name, nth = 0) => async (p) => p.getByRole(r, { name }).nth(nth).click()
const hover = (locator) => async (p) => p.locator(locator).first().hover()
const press = (key) => async (p) => p.keyboard.press(key)
const wait = (ms) => async (p) => p.waitForTimeout(ms)
const both = [WIDE, NARROW]
// Today's "Treadmill 2,855 · Phone 3,562" under the ring: each source holds its side of the middle, so a count that
// gains a digit while walking pushes only its own label outwards, by a digit's width. That is the design. The bar
// above them is split by those counts, so its parts move as the treadmill's share grows.
const TODAY_SOURCES = "[aria-label='Steps today'] ul > li, [aria-label='Steps today'] span.rounded-full.h-full"
// The Care card's bars (lubrication by distance and time, the warranty) are as long as their value.
const CARE_BARS = "#care [role=meter] > div"
const CARE_STATES = [
  ["ok", "mock=idle"],
  ["soon", "mock=idle&care=soon"],
  ["due", "mock=idle&care=due"],
  ["overdue", "mock=idle&care=overdue"],
  ["never", "mock=disconnected&care=never"],
  ["new", "mock=idle&care=new&profile=generic"],
  ["warranty-soon", "mock=idle&warranty=soon"],
  ["warranty-ended", "mock=idle&warranty=ended"],
  ["warranty-none", "mock=idle&warranty=none"],
  ["running", "mock=running&care=soon"],
]
const scrollToCare = async (p) => {
  await p.locator("#care").scrollIntoViewIfNeeded()
  await p.waitForTimeout(300)
}

/**
 * Interactive flows. Each step does one thing, then the state is checked and screenshotted. `kind`:
 *   expand   something grows in place: nothing else may move sideways
 *   state    the app changes state (the belt starts, a pad stops answering): nothing may move sideways
 *   overlay  a popup, dialog or tooltip opens over the page: the page under it may not move
 *   navigate the page changes (a panel opens): only the static checks
 * `allow` (on a step, or on the flow for all its steps) lists selectors whose elements may move or change width
 * there on purpose.
 */
const FLOWS = [
  {
    name: "today-belt",
    url: "/?mock=idle#/",
    viewports: both,
    allow: [TODAY_SOURCES],
    steps: [
      { name: "options-menu", kind: "overlay", run: role("button", "Treadmill options") },
      { name: "menu-closed", kind: "overlay", run: press("Escape") },
      { name: "faster-tooltip", kind: "overlay", run: hover("[aria-label=Faster]"), wait: 900 },
      { name: "start", kind: "state", run: async (p) => { await p.mouse.move(1, 1); await p.getByRole("button", { name: /Start walking/ }).click() }, wait: 900, allow: ["[aria-label=Treadmill] .flex.gap-2 > button"] },
      { name: "running", kind: "state", run: wait(5500), allow: ["[aria-label=Treadmill] .flex.gap-2 > button"] },
      { name: "faster-keys", kind: "state", run: async (p) => { await p.keyboard.press("ArrowUp"); await p.keyboard.press("ArrowUp") }, wait: 1500 },
      { name: "pad-tip", kind: "overlay", run: hover("[aria-label='This walk'] [data-slot=tooltip-trigger]"), wait: 900 },
      { name: "pause-slowing", kind: "state", run: async (p) => { await p.mouse.move(1, 1); await p.getByRole("button", { name: /^Pause/ }).click() }, wait: 400 },
      { name: "paused", kind: "state", run: wait(4000) },
      { name: "resume", kind: "state", run: role("button", /Resume/), wait: 5000 },
      { name: "end-walk", kind: "state", run: role("button", /End walk/), wait: 3500, allow: ["[aria-label=Treadmill] .flex.gap-2 > button"] },
    ],
  },
  {
    name: "today-stale",
    url: "/?mock=stale#/",
    viewports: both,
    steps: [{ name: "not-answering", kind: "state", run: wait(4500) }],
  },
  {
    name: "today-connect",
    url: "/?mock=disconnected#/",
    viewports: both,
    steps: [
      { name: "connecting", kind: "state", run: role("button", /^Connect/), wait: 700 },
      { name: "connected", kind: "navigate", run: wait(6000) },
    ],
  },
  {
    name: "today-trot",
    url: "/?mock=disconnected&trot=running#/",
    viewports: both,
    steps: [{ name: "how-to-stop", kind: "expand", run: async (p) => p.getByText("How to stop Trot").first().click(), wait: 600 }],
  },
  {
    name: "today-no-switches-menu",
    url: "/?mock=no-switches#/",
    viewports: [WIDE],
    steps: [{ name: "options-menu", kind: "overlay", run: role("button", "Treadmill options"), wait: 600 }],
  },
  {
    name: "calendar-day",
    url: `/?mock=running#/calendar?day=${dayKey(-1)}`,
    viewports: both,
    steps: [
      { name: "hour-tooltip", kind: "overlay", run: async (p) => { const c = p.locator("[data-day-panel] .recharts-surface").first(); const b = await c.boundingBox(); await p.mouse.move(b.x + b.width * 0.55, b.y + b.height * 0.6) }, wait: 700 },
      { name: "session-open", kind: "expand", run: async (p) => { await p.mouse.move(1, 1); await p.locator("[data-day-panel] [data-slot=collapsible-trigger]").first().click() }, wait: 1200 },
      { name: "minute-tooltip", kind: "overlay", run: async (p) => { const c = p.locator("[data-day-panel] [aria-label^='Speed and steps'] .recharts-surface").first(); const b = await c.boundingBox(); await p.mouse.move(b.x + b.width * 0.4, b.y + b.height * 0.5) }, wait: 700 },
      { name: "delete-confirm", kind: "overlay", run: async (p) => { await p.mouse.move(1, 1); await p.locator("[data-day-panel]").getByRole("button", { name: /Delete/ }).first().click() }, wait: 500 },
      { name: "delete-closed", kind: "overlay", run: press("Escape"), wait: 400 },
      { name: "session-closed", kind: "expand", run: async (p) => p.locator("[data-day-panel] [data-slot=collapsible-trigger]").first().click(), wait: 900 },
      { name: "add-steps", kind: "expand", run: async (p) => p.locator("[data-day-panel]").getByRole("button", { name: "Add steps" }).click(), wait: 500 },
      { name: "add-steps-typed", kind: "expand", run: async (p) => { await p.locator("[data-day-panel] input").first().fill("2500"); await p.locator("[data-day-panel] input[aria-label=Note]").fill("A long walk in the woods with the phone left in the car by the lake, all afternoon") }, wait: 300 },
      // The day's total grows by the steps added: its source bar may change, nothing else.
      { name: "add-steps-saved", kind: "expand", run: async (p) => p.locator("[data-day-panel] form").getByRole("button", { name: "Add steps" }).click(), wait: 1200, allow: ["[data-day-panel] span.rounded-full.h-full"] },
      { name: "day-before", kind: "navigate", run: role("button", "Day before"), wait: 900 },
    ],
  },
  {
    name: "calendar-today-live",
    url: `/?mock=running#/calendar?day=${dayKey(0)}`,
    viewports: both,
    steps: [
      { name: "live-session-open", kind: "expand", run: async (p) => p.locator("[data-day-panel] [data-slot=collapsible-trigger]").last().click(), wait: 1200 },
      { name: "add-steps", kind: "expand", run: async (p) => p.locator("[data-day-panel]").getByRole("button", { name: "Add steps" }).click(), wait: 500 },
    ],
  },
  {
    name: "calendar-month",
    url: "/?mock=idle#/calendar",
    viewports: both,
    steps: [
      { name: "day-tip", kind: "overlay", run: async (p) => p.locator("[role=gridcell][aria-selected] button, [role=gridcell][aria-selected] [data-slot=tooltip-trigger], [role=gridcell] > button").nth(8).hover(), wait: 900 },
      { name: "open-day", kind: "navigate", run: async (p) => { await p.mouse.move(1, 1); await p.locator("[role=gridcell] > button").nth(8).click() }, wait: 900 },
      { name: "week", kind: "navigate", run: async (p) => { await p.keyboard.press("Escape"); await p.waitForTimeout(400); await p.keyboard.press("w") }, wait: 900 },
      { name: "week-session", kind: "navigate", run: async (p) => p.locator("[aria-label='Days of the week'] button[aria-expanded]").first().click(), wait: 900 },
    ],
  },
  {
    name: "calendar-empty-month",
    url: "/?mock=empty#/calendar",
    viewports: both,
    steps: [{ name: "add-by-hand", kind: "navigate", run: async (p) => p.getByRole("button", { name: /Add steps by hand/ }).click(), wait: 900 }, { name: "add-steps-form", kind: "expand", run: async (p) => p.getByRole("button", { name: "Add steps" }).last().click(), wait: 500 }],
  },
  {
    name: "trends",
    url: "/?mock=idle#/trends",
    viewports: both,
    steps: [
      { name: "daily-tooltip", kind: "overlay", run: async (p) => { const c = p.locator(".recharts-surface").first(); const b = await c.boundingBox(); await p.mouse.move(b.x + b.width * 0.7, b.y + b.height * 0.6) }, wait: 700 },
      { name: "range-90", kind: "state", run: async (p) => { await p.mouse.move(1, 1); await p.getByText("90 days").click() }, wait: 900 },
      { name: "heatmap-day", kind: "overlay", run: async (p) => { await p.locator("[aria-label^='Steps by day'] [aria-label]").nth(200).hover() }, wait: 900 },
    ],
  },
  {
    // The connected treadmill is not listed again under "Your treadmills": rename and forget the second one.
    name: "devices",
    url: "/?mock=idle&profile=two#/devices",
    viewports: both,
    steps: [
      { name: "rename", kind: "expand", run: async (p) => p.getByRole("button", { name: /^Rename / }).first().click(), wait: 400 },
      { name: "rename-long", kind: "expand", run: async (p) => p.getByRole("textbox", { name: "Name" }).fill("CyberPad in the study, by the window, with a very long name"), wait: 300 },
      { name: "rename-saved", kind: "expand", run: async (p) => p.getByRole("textbox", { name: "Name" }).press("Enter"), wait: 900 },
      { name: "forget-confirm", kind: "overlay", run: async (p) => p.getByRole("button", { name: /^Forget / }).first().click(), wait: 500 },
      { name: "forget-closed", kind: "overlay", run: press("Escape"), wait: 400 },
      { name: "beep-off", kind: "state", run: async (p) => p.getByRole("switch", { name: "Beep" }).click(), wait: 900 },
    ],
  },
  {
    name: "devices-scan",
    url: "/?mock=disconnected#/devices",
    viewports: both,
    steps: [
      { name: "scanning", kind: "expand", run: role("button", /Find treadmills/), wait: 1500 },
      { name: "found", kind: "expand", run: wait(4000) },
    ],
  },
  {
    // The connected card holds what its saved row used to: the totals, Connect by itself, and Forget in its "…" menu.
    // What it can do and its details fold away under "About this treadmill"; the lubrication interval is changed in
    // place on the Care card.
    name: "devices-card",
    url: "/?mock=idle#/devices",
    viewports: both,
    steps: [
      { name: "about-open", kind: "expand", run: role("button", "About this treadmill"), wait: 700 },
      { name: "about-closed", kind: "expand", run: role("button", "About this treadmill"), wait: 700 },
      { name: "more-menu", kind: "overlay", run: role("button", /^More for/), wait: 500 },
      { name: "forget-confirm", kind: "overlay", run: role("menuitem", /^Forget/), wait: 600 },
      { name: "forget-closed", kind: "overlay", run: press("Escape"), wait: 500 },
      { name: "auto-connect-off", kind: "state", run: async (p) => p.getByRole("switch", { name: /^Connect by itself/ }).click(), wait: 900 },
      { name: "interval-open", kind: "expand", run: async (p) => { await scrollToCare(p); await p.getByRole("button", { name: "Change how often to lubricate" }).click() }, wait: 500 },
      { name: "interval-typed", kind: "expand", run: async (p) => p.getByRole("textbox", { name: "Lubricate every" }).fill("150"), wait: 300 },
      // A shorter interval moves the bars along, as it should.
      { name: "interval-saved", kind: "expand", run: async (p) => p.getByRole("form", { name: "How often to lubricate" }).getByRole("button", { name: "Save" }).click(), wait: 1200, allow: [CARE_BARS] },
      { name: "interval-reset-open", kind: "expand", run: async (p) => p.getByRole("button", { name: "Change how often to lubricate" }).click(), wait: 900 },
      { name: "interval-reset", kind: "expand", run: async (p) => p.getByRole("button", { name: /^Use the treadmill/ }).click(), wait: 1200, allow: [CARE_BARS] },
    ],
  },
  {
    name: "devices-interval-miles",
    url: "/?mock=idle&units=imperial&fail=profile#/devices",
    viewports: [NARROW],
    steps: [
      { name: "interval-open", kind: "expand", run: async (p) => { await scrollToCare(p); await p.getByRole("button", { name: "Change how often to lubricate" }).click() }, wait: 900 },
      // Refused: the form stays with what was typed, a toast says why.
      { name: "interval-refused", kind: "expand", run: async (p) => p.getByRole("form", { name: "How often to lubricate" }).getByRole("button", { name: "Save" }).click(), wait: 1200 },
    ],
  },
  {
    name: "devices-broken-photo",
    url: "/?mock=idle&profile=broken-photo#/devices",
    viewports: both,
    steps: [{ name: "cannot-be-shown", kind: "state", run: wait(1500) }],
  },
  {
    // The belt paused: every speed control is dimmed and says why on hover; ↑ / ↓ answer with one soft bump.
    name: "speed-paused",
    url: "/?mock=paused#/",
    viewports: both,
    steps: [
      { name: "hint", kind: "overlay", run: hover("[data-speed-hint]"), wait: 900 },
      { name: "keys-refused", kind: "state", run: async (p) => { await p.mouse.move(1, 1); for (let i = 0; i < 4; i++) await p.keyboard.press("ArrowUp"); await p.keyboard.press("ArrowDown") }, wait: 800 },
    ],
  },
  {
    // Paused from the remote: the controls dim while the belt slows down; a speed already on its way is refused (409),
    // the readout goes back and one message says why.
    name: "speed-stopping",
    url: "/?mock=running#/",
    viewports: both,
    steps: [
      { name: "refused-race", kind: "state", run: async (p) => p.evaluate(() => { window.treadMock.world.pause(); document.querySelector("[aria-label=Faster]").click(); document.querySelector("[aria-label=Faster]").click() }), wait: 1500, allow: ["[aria-label=Treadmill] .flex.gap-2 > button"] },
      { name: "slowing-hint", kind: "overlay", run: hover("[data-speed-hint]"), wait: 900 },
    ],
  },
  {
    name: "mini-speed-paused",
    url: "/?view=mini&mock=paused",
    viewports: [MINI],
    steps: [{ name: "hint", kind: "overlay", run: hover("[data-speed-hint]"), wait: 900 }],
  },
  {
    name: "mini-care-mark",
    url: "/?view=mini&mock=running&care=overdue&profile=incline-on",
    viewports: [MINI],
    steps: [{ name: "tip", kind: "overlay", run: async (p) => p.getByRole("button", { name: /\. Open Tread$/ }).hover(), wait: 900 }],
  },
  {
    name: "devices-trot",
    url: "/?mock=disconnected&trot=running#/devices",
    viewports: both,
    steps: [{ name: "how-to-stop", kind: "expand", run: async (p) => p.getByText("How to stop Trot").first().click(), wait: 600 }],
  },
  {
    name: "settings",
    url: "/?mock=idle&trot=found#/settings",
    viewports: both,
    steps: [
      { name: "drop-over", kind: "expand", run: async (p) => p.getByText("Drop export.zip here").evaluate((el) => { const zone = el.closest(".border-dashed"); zone.dispatchEvent(new DragEvent("dragover", { bubbles: true, cancelable: true, dataTransfer: new DataTransfer() })) }), wait: 300 },
      { name: "drop-left", kind: "expand", run: async (p) => p.getByText("Drop it to import").evaluate((el) => el.closest(".border-dashed").dispatchEvent(new DragEvent("dragleave", { bubbles: true }))), wait: 300 },
      { name: "import-sending", kind: "expand", run: async (p) => p.locator("input[type=file]").setInputFiles({ name: "export.zip", mimeType: "application/zip", buffer: Buffer.alloc(2_000_000) }), wait: 250 },
      { name: "import-done", kind: "expand", run: wait(2500) },
      { name: "import-remove-confirm", kind: "overlay", run: async (p) => p.getByRole("button", { name: /^Remove the import/ }).first().click(), wait: 500 },
      { name: "import-remove-closed", kind: "overlay", run: press("Escape"), wait: 400 },
      { name: "import-failed", kind: "expand", run: async (p) => { await p.getByRole("button", { name: "Done" }).click(); await p.locator("input[type=file]").setInputFiles({ name: "holiday photo from the beach in summer.png", mimeType: "image/png", buffer: Buffer.alloc(10) }) }, wait: 1500 },
      { name: "trot-import", kind: "expand", run: role("button", "Import walks"), wait: 1800 },
      { name: "network-on", kind: "expand", run: async (p) => p.getByRole("switch", { name: "Receive steps over the network" }).click(), wait: 900 },
      { name: "sound-check", kind: "overlay", run: role("button", /Sound check/), wait: 700 },
      { name: "sound-check-play", kind: "overlay", run: async (p) => p.getByRole("button", { name: /^Play / }).first().click(), wait: 500 },
      { name: "sound-check-closed", kind: "overlay", run: press("Escape"), wait: 600 },
    ],
  },
  {
    name: "mini",
    url: "/?view=mini&mock=idle",
    viewports: [MINI],
    steps: [
      { name: "start", kind: "state", run: role("button", /^Start/), wait: 6000, allow: ["[aria-label=Treadmill] button"] },
      { name: "pause", kind: "state", run: role("button", /^Pause/), wait: 4000, allow: ["[aria-label=Treadmill] button"] },
    ],
  },
  {
    name: "mini-connect",
    url: "/?view=mini&mock=disconnected",
    viewports: [MINI],
    steps: [{ name: "connect", kind: "state", run: role("button", /^Connect/), wait: 6000 }],
  },
  // ── Care: the odometer, lubrication, the log, the warranty, the reminders and the break advice ──
  // Each lubrication and warranty state at rest (&care=, &warranty=; README "Mock scenarios").
  ...CARE_STATES.map(([name, query]) => resting(`care-${name}`, `/?${query}#/devices`, both)),
  {
    name: "care-card",
    url: "/?mock=idle#/devices",
    viewports: both,
    // The bars' lengths and the state words follow the log on purpose; an earlier toast steps back as the next arrives.
    allow: [CARE_BARS, "[data-sonner-toast]"],
    steps: [
      { name: "odometer-edit", kind: "expand", run: async (p) => { await scrollToCare(p); await p.getByRole("button", { name: "Edit the use before Tread" }).click() }, wait: 500 },
      { name: "odometer-typed", kind: "expand", run: async (p) => p.locator("#care form input").first().fill("120.5"), wait: 300 },
      { name: "odometer-saved", kind: "expand", run: async (p) => p.locator("#care form").getByRole("button", { name: "Save" }).click(), wait: 1200 },
      { name: "entry-edit", kind: "expand", run: async (p) => p.getByRole("button", { name: /^Edit the entry/ }).first().click(), wait: 500 },
      { name: "entry-typed", kind: "expand", run: async (p) => p.locator("#care form input[placeholder^=Optional]").fill("Silicone oil, 8 ml at the centre of the deck, then a slow five minutes to spread it"), wait: 300 },
      { name: "entry-saved", kind: "expand", run: async (p) => p.locator("#care form").getByRole("button", { name: "Save" }).click(), wait: 1200 },
      { name: "log-add", kind: "expand", run: role("button", "Add to the log"), wait: 500 },
      { name: "log-add-cancel", kind: "expand", run: async (p) => p.locator("#care form").getByRole("button", { name: "Cancel" }).click(), wait: 400 },
      { name: "lubricated", kind: "expand", run: role("button", /I lubricated it/), wait: 1500 },
      { name: "log-all", kind: "expand", run: role("button", /^Show all/), wait: 500 },
      { name: "entry-removed", kind: "expand", run: async (p) => p.getByRole("button", { name: /^Remove the entry/ }).first().click(), wait: 1200 },
      { name: "warranty-edit", kind: "expand", run: async (p) => p.getByRole("button", { name: /purchase date$/ }).click(), wait: 500 },
    ],
  },
  {
    name: "care-overdue-lubricated",
    url: "/?mock=idle&care=overdue#/devices",
    viewports: both,
    allow: [CARE_BARS],
    steps: [{ name: "lubricated", kind: "expand", run: async (p) => { await scrollToCare(p); await p.getByRole("button", { name: /I lubricated it/ }).click() }, wait: 1500 }],
  },
  {
    name: "care-new-purchase",
    url: "/?mock=idle&care=new&profile=generic#/devices",
    viewports: both,
    steps: [
      { name: "add-before", kind: "expand", run: async (p) => { await scrollToCare(p); await p.getByRole("button", { name: "Edit the use before Tread" }).click() }, wait: 500 },
      { name: "add-purchase", kind: "expand", run: role("button", "Add the purchase date"), wait: 500 },
    ],
  },
  {
    // Lubrication due, then the warranty's turn once it is dismissed, then nothing: the line's place stays.
    name: "today-reminders",
    url: "/?mock=idle&care=due&warranty=soon#/",
    viewports: both,
    allow: [TODAY_SOURCES],
    steps: [
      { name: "dismiss-lubrication", kind: "state", run: async (p) => p.getByRole("button", { name: /^Dismiss: / }).click(), wait: 500 },
      { name: "dismiss-warranty", kind: "state", run: async (p) => p.getByRole("button", { name: /^Dismiss: / }).click(), wait: 500 },
      { name: "to-care", kind: "navigate", run: async (p) => { await p.reload(); await p.waitForTimeout(1500); await p.evaluate(() => localStorage.clear()); await p.reload(); await p.waitForTimeout(1500); await p.getByRole("link", { name: "Care" }).click() }, wait: 1200 },
    ],
  },
  {
    // The belt passes the break advice under way (59.95 min run at the start, 60 by default): the key hints' line
    // turns into the advice in place.
    name: "today-advisory",
    url: "/?mock=running&beltrun=59.95#/",
    viewports: both,
    allow: [TODAY_SOURCES],
    steps: [{ name: "advice-shown", kind: "state", run: wait(4500) }],
  },
  resting("today-advisory-passed", "/?mock=running&beltrun=75&care=overdue#/", both),
  resting("today-advisory-paused", "/?mock=paused&beltrun=75#/", both),
  resting("mini-reminder", "/?view=mini&mock=idle&care=overdue", [MINI]),
  resting("mini-reminder-warranty", "/?view=mini&mock=running&care=ok&warranty=soon", [MINI]),
  {
    name: "settings-break",
    url: "/?mock=idle#/settings",
    viewports: both,
    steps: [
      { name: "break-off", kind: "state", run: async (p) => p.getByRole("switch", { name: "Suggest a break" }).click(), wait: 700 },
      { name: "break-on", kind: "state", run: async (p) => p.getByRole("switch", { name: "Suggest a break" }).click(), wait: 700 },
      { name: "break-typed", kind: "state", run: async (p) => p.getByRole("textbox", { name: "Suggest a break after" }).fill("45"), wait: 1200 },
    ],
  },
]

// The treadmill's profile, photo and manual incline (?profile=, mock/profile.ts): nothing may move when the incline is
// flipped (on Devices, and on Today while walking), the profile sheet opens, a photo goes up, fails or is removed, or a
// saved treadmill's details unfold.
const PNG_HEAD = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]
const photoFile = (p, file) => p.locator("[data-slot=photo-stage] input[type=file]").first().setInputFiles(file)
const findInclineWalk = async (p) => {
  for (let back = 1; back < 40; back++) {
    await p.evaluate((k) => (location.hash = `#/calendar?day=${k}`), dayKey(-back))
    await p.waitForTimeout(600)
    const rows = p.locator("[data-day-panel] [data-slot=collapsible-trigger]")
    for (let i = 0; i < (await rows.count()); i++) {
      await rows.nth(i).click()
      await p.waitForTimeout(450)
      const note = p.locator("[data-day-panel]").getByText("The treadmill counted")
      if (await note.count()) return note.first().scrollIntoViewIfNeeded()
      await rows.nth(i).click()
      await p.waitForTimeout(250)
    }
  }
}
FLOWS.push(
  {
    name: "profile-devices",
    url: "/?mock=idle#/devices",
    viewports: both,
    steps: [
      { name: "incline-on", kind: "state", run: async (p) => p.getByRole("switch", { name: "Incline 3 %" }).click(), wait: 900 },
      { name: "incline-off", kind: "state", run: async (p) => p.getByRole("switch", { name: "Incline 3 %" }).click(), wait: 900 },
      { name: "edit-open", kind: "overlay", run: role("button", /^Edit CyberPad/), wait: 900 },
      { name: "edit-typed", kind: "overlay", run: async (p) => p.getByRole("textbox", { name: "Name it is sold under" }).fill("UREVO SpaceWalk E3S, the one in the study by the window"), wait: 300 },
      { name: "edit-closed", kind: "overlay", run: press("Escape"), wait: 600 },
      { name: "photo-error", kind: "state", run: async (p) => photoFile(p, { name: "notes.png", mimeType: "image/png", buffer: Buffer.from("not a picture at all") }), wait: 2000 },
      { name: "photo-uploading", kind: "state", run: async (p) => photoFile(p, { name: "pad.png", mimeType: "image/png", buffer: Buffer.concat([Buffer.from(PNG_HEAD), Buffer.alloc(300_000)]) }), wait: 450 },
      { name: "photo-uploaded", kind: "state", run: wait(2200) },
      { name: "photo-removed", kind: "state", run: async (p) => { await p.locator("[data-slot=photo-stage]").first().hover(); await p.getByRole("button", { name: "Remove the photo" }).first().click() }, wait: 1500 },
    ],
  },
  {
    name: "profile-no-photo",
    url: "/?mock=idle&profile=no-photo#/devices",
    viewports: both,
    steps: [{ name: "photo-too-big", kind: "state", run: async (p) => photoFile(p, { name: "big.jpg", mimeType: "image/jpeg", buffer: Buffer.concat([Buffer.from([0xff, 0xd8, 0xff]), Buffer.alloc(10.5 * 1024 * 1024)]) }), wait: 2600 }],
  },
  {
    name: "profile-generic",
    url: "/?mock=idle&profile=generic#/devices",
    viewports: both,
    steps: [{ name: "edit-open", kind: "overlay", run: role("button", /^Edit FS-/), wait: 900 }],
  },
  resting("profile-generic@today", "/?mock=running&profile=generic#/", both),
  resting("profile-motorised@devices", "/?mock=idle&profile=motorised#/devices", both),
  resting("profile-motorised@today", "/?mock=running&profile=motorised#/", both),
  {
    name: "profile-saved",
    url: "/?mock=disconnected#/devices",
    viewports: both,
    steps: [
      { name: "details-open", kind: "expand", run: role("button", /^Details of/), wait: 700 },
      { name: "details-closed", kind: "expand", run: role("button", /^Details of/), wait: 700 },
    ],
  },
  {
    name: "profile-two",
    url: "/?mock=idle&profile=two#/devices",
    viewports: both,
    steps: [{ name: "details-open", kind: "expand", run: role("button", /^Details of/), wait: 700 }],
  },
  {
    name: "today-incline",
    url: "/?mock=running#/",
    viewports: both,
    allow: [TODAY_SOURCES],
    steps: [
      { name: "incline-tip", kind: "overlay", run: hover("[aria-label='About the incline']"), wait: 900 },
      { name: "incline-on", kind: "state", run: async (p) => { await p.mouse.move(1, 1); await p.getByRole("switch", { name: "Incline 3 %" }).click() }, wait: 3000 },
      { name: "incline-off", kind: "state", run: async (p) => p.getByRole("switch", { name: "Incline 3 %" }).click(), wait: 3000 },
    ],
  },
  {
    name: "today-incline-on",
    url: "/?mock=running&profile=incline-on#/",
    viewports: both,
    allow: [TODAY_SOURCES],
    steps: [{ name: "energy-tip", kind: "overlay", run: hover("[aria-label='This walk'] p[data-slot=tooltip-trigger]"), wait: 900 }],
  },
  resting("profile-incline-on@mini", "/?view=mini&mock=running&profile=incline-on", [MINI]),
  {
    name: "calendar-incline-walk",
    url: "/?mock=idle#/calendar",
    viewports: both,
    steps: [{ name: "walk-open", kind: "navigate", run: findInclineWalk, wait: 600 }],
  },
  // Every new request refused (?fail=, README "Mock scenarios"): the control goes back, the message has its place,
  // and nothing moves for it.
  {
    name: "fail-incline",
    url: "/?mock=running&fail=incline#/",
    viewports: both,
    allow: [TODAY_SOURCES, "[data-sonner-toast]"],
    steps: [{ name: "refused", kind: "state", run: async (p) => p.getByRole("switch", { name: "Incline 3 %" }).click(), wait: 1500 }],
  },
  {
    name: "fail-photo",
    url: "/?mock=idle&fail=photo#/devices",
    viewports: both,
    steps: [
      { name: "upload-refused", kind: "state", run: async (p) => photoFile(p, { name: "pad.png", mimeType: "image/png", buffer: Buffer.concat([Buffer.from(PNG_HEAD), Buffer.alloc(2000)]) }), wait: 1500 },
      { name: "remove-refused", kind: "state", run: async (p) => { await p.getByRole("button", { name: "Dismiss" }).first().click(); await p.locator("[data-slot=photo-stage]").first().hover(); await p.getByRole("button", { name: "Remove the photo" }).first().click() }, wait: 1500 },
    ],
  },
  resting("fail-photo-load", "/?mock=idle&fail=photo-load#/devices", both),
  { ...resting("fail-profile-load", "/?mock=idle&fail=profile-load#/devices", both), steps: [{ name: "given-up", kind: "state", run: wait(9000) }] },
  {
    name: "fail-profile-save",
    url: "/?mock=idle&fail=profile#/devices",
    viewports: both,
    steps: [
      { name: "edit-open", kind: "overlay", run: role("button", /^Edit CyberPad/), wait: 900 },
      { name: "refused", kind: "overlay", run: async (p) => { await p.getByRole("textbox", { name: "Name it is sold under" }).fill("My E3S"); await p.getByRole("button", { name: "Save" }).click() }, wait: 1200 },
    ],
  },
  { ...resting("fail-care-load", "/?mock=idle&fail=care-load#/devices", both), steps: [{ name: "given-up", kind: "state", run: async (p) => { await p.waitForTimeout(8000); await scrollToCare(p) } }] },
  {
    name: "fail-care-save",
    url: "/?mock=idle&fail=care#/devices",
    viewports: both,
    allow: ["[data-sonner-toast]"],
    steps: [
      { name: "odometer-refused", kind: "expand", run: async (p) => { await scrollToCare(p); await p.getByRole("button", { name: "Edit the use before Tread" }).click(); await p.locator("#care form").getByRole("button", { name: "Save" }).click() }, wait: 1200 },
      { name: "lubricated-refused", kind: "expand", run: async (p) => { await p.locator("#care form").getByRole("button", { name: "Cancel" }).click(); await p.getByRole("button", { name: /I lubricated it/ }).click() }, wait: 1200 },
    ],
  },
  {
    name: "fail-settings",
    url: "/?mock=idle&fail=settings#/settings",
    viewports: both,
    allow: ["[data-sonner-toast]"],
    steps: [{ name: "break-refused", kind: "state", run: async (p) => p.getByRole("switch", { name: "Suggest a break" }).click(), wait: 1200 }],
  },
  // Long numbers and names on the profile and the Care card.
  resting("edge-odometer", "/?mock=running&odometer=987654&care=overdue#/devices", both),
  resting("edge-odometer-imperial", "/?mock=idle&odometer=987654&units=imperial#/devices", both),
  { ...resting("edge-odometer-de", "/?mock=idle&odometer=123456#/devices", [WIDE]), locale: "de-DE" },
  {
    name: "edge-long-profile",
    url: "/?mock=idle#/devices",
    viewports: both,
    steps: [
      { name: "long-product", kind: "navigate", run: async (p) => { await p.getByRole("button", { name: /^Edit CyberPad/ }).first().click(); await p.waitForTimeout(700); await p.getByRole("textbox", { name: "Name it is sold under" }).fill("UREVOSpaceWalkE3SFoldableWalkingPadUnderDeskTreadmillWithInclineAndRemote"); await p.getByRole("textbox", { name: "Specification 1, value" }).fill("SixKilometresPerHourAtMostWithTheHandsetRemoteOrTheAppNoSpacesAnywhere"); await p.getByRole("button", { name: "Save" }).click() }, wait: 1500 },
      { name: "long-name", kind: "navigate", run: async (p) => { await p.getByRole("button", { name: /^Rename / }).first().click(); await p.getByRole("textbox", { name: "Name" }).fill(LONG_WORD); await p.getByRole("textbox", { name: "Name" }).press("Enter") }, wait: 1200 },
      { name: "long-note", kind: "navigate", run: async (p) => { await scrollToCare(p); await p.getByRole("button", { name: "Add to the log" }).click(); await p.locator("#care form input[placeholder^=Optional]").fill(LONG_WORD + LONG_WORD); await p.locator("#care form").getByRole("button", { name: "Add" }).click() }, wait: 1500 },
    ],
  },
  resting("mini-reminder-incline", "/?view=mini&mock=running&care=overdue&profile=incline-on", [MINI]),
)

/** Pages that grow past their scroller when something opens, for the classic pass. */
const GROWING = [
  {
    name: "tall-devices-trot",
    url: "/?mock=disconnected&trot=running#/devices",
    viewports: [TALL],
    steps: [{ name: "how-to-stop", kind: "expand", run: async (p) => p.getByText("How to stop Trot").first().click(), wait: 600 }],
  },
  {
    name: "tall-devices-details",
    url: "/?mock=disconnected&profile=two#/devices",
    viewports: [TALL],
    steps: [{ name: "details-open", kind: "expand", run: async (p) => p.getByRole("button", { name: /^Details of/ }).last().click(), wait: 700 }],
  },
  {
    name: "tall-today-start",
    url: "/?mock=idle#/",
    viewports: [TALL],
    allow: [TODAY_SOURCES],
    steps: [{ name: "running", kind: "state", run: role("button", /Start walking/), wait: 6500, allow: ["[aria-label=Treadmill] .flex.gap-2 > button"] }],
  },
  {
    name: "tall-calendar-empty-day",
    url: `/?mock=idle#/calendar?day=${dayKey(-400)}`,
    viewports: [{ ...TALL, height: 760 }],
    steps: [
      { name: "add-steps", kind: "expand", run: async (p) => p.locator("[data-day-panel]").getByRole("button", { name: "Add steps" }).click(), wait: 500 },
      { name: "add-steps-typed", kind: "expand", run: async (p) => p.locator("[data-day-panel] input").first().fill("2500"), wait: 300 },
    ],
  },
  {
    name: "tall-calendar-session",
    url: `/?mock=idle#/calendar?day=${dayKey(-1)}`,
    viewports: [TALL],
    steps: [
      { name: "session-open", kind: "expand", run: async (p) => p.locator("[data-day-panel] [data-slot=collapsible-trigger]").first().click(), wait: 1200 },
      { name: "add-steps", kind: "expand", run: async (p) => p.locator("[data-day-panel]").getByRole("button", { name: "Add steps" }).click(), wait: 500 },
    ],
  },
]

/**
 * The edges: numbers a digit or two longer than the mock's, a tiny and a huge goal, miles and Sunday weeks, a German
 * Mac (the page must stay English), keys pressed faster than the belt answers, a window resized with a panel open,
 * and names and notes with no space to wrap at. `locale` is the browser's.
 */
const EDGE_VIEWS = [
  ["today", "#/"],
  ["calendar-month", "#/calendar"],
  ["calendar-week", "#/calendar?view=week"],
  ["calendar-day", `#/calendar?day=${dayKey(0)}`],
  ["trends", "#/trends"],
  ["devices", "#/devices"],
  ["settings", "#/settings"],
]
const EDGE_SETS = [
  ["edge-6-digits", "mock=running&steps=123456&goal=50000"],
  ["edge-5-digits", "mock=goal-met&steps=48210&goal=50000"],
  ["edge-goal-500", "mock=idle&goal=500"],
  ["edge-imperial-sunday", "mock=running&units=imperial&week=sunday"],
]
const LONG_WORD = "TreadmillInTheStudyByTheWindowWithAVeryLongNameAndNoSpaces"
const EDGE = [
  ...EDGE_SETS.flatMap(([name, query]) => [
    ...EDGE_VIEWS.map(([view, hash]) => resting(`${name}@${view}`, `/?${query}${hash}`, both)),
    resting(`${name}@mini`, `/?view=mini&${query}`, [MINI]),
  ]),
  ...EDGE_VIEWS.map(([view, hash]) => ({ ...resting(`edge-de-locale@${view}`, `/?mock=running${hash}`, [WIDE]), locale: "de-DE" })),
  {
    name: "edge-rapid-keys",
    url: "/?mock=running#/",
    viewports: both,
    allow: [TODAY_SOURCES, "[aria-label=Treadmill] .flex.gap-2 > button"],
    steps: [
      { name: "up-30", kind: "state", run: async (p) => { for (let i = 0; i < 30; i++) await p.keyboard.press("ArrowUp", { delay: 5 }) }, wait: 1500 },
      { name: "down-30", kind: "state", run: async (p) => { for (let i = 0; i < 30; i++) await p.keyboard.press("ArrowDown", { delay: 5 }) }, wait: 1500 },
      { name: "space-x5", kind: "state", run: async (p) => { for (let i = 0; i < 5; i++) await p.keyboard.press("Space", { delay: 20 }) }, wait: 5000 },
      { name: "views-1-5", kind: "navigate", run: async (p) => { for (const k of "1234512345t") await p.keyboard.press(k, { delay: 10 }) }, wait: 1500 },
    ],
  },
  {
    name: "edge-resize-panel",
    url: `/?mock=running#/calendar?day=${dayKey(0)}`,
    viewports: [WIDE],
    steps: [
      { name: "add-steps", kind: "expand", run: async (p) => p.locator("[data-day-panel]").getByRole("button", { name: "Add steps" }).click(), wait: 500 },
      { name: "at-1400", kind: "navigate", run: async (p) => p.setViewportSize({ width: 1400, height: 780 }), wait: 600 },
      { name: "at-940", kind: "navigate", run: async (p) => p.setViewportSize({ width: 940, height: 640 }), wait: 600 },
      { name: "at-1180", kind: "navigate", run: async (p) => p.setViewportSize({ width: 1180, height: 780 }), wait: 600 },
      { name: "week-at-940", kind: "navigate", run: async (p) => { await p.keyboard.press("Escape"); await p.keyboard.press("w"); await p.setViewportSize({ width: 940, height: 640 }) }, wait: 900 },
    ],
  },
  {
    name: "edge-long-words",
    url: `/?mock=running#/devices`,
    viewports: both,
    steps: [
      { name: "rename", kind: "navigate", run: async (p) => { await p.getByRole("button", { name: /^Rename / }).first().click(); await p.getByRole("textbox", { name: "Name" }).fill(LONG_WORD); await p.getByRole("textbox", { name: "Name" }).press("Enter") }, wait: 900 },
      { name: "today", kind: "navigate", run: press("1"), wait: 1200 },
      { name: "day-note", kind: "navigate", run: async (p) => { await p.keyboard.press("2"); await p.waitForTimeout(600); await p.keyboard.press("Enter"); await p.waitForTimeout(600); await p.locator("[data-day-panel]").getByRole("button", { name: "Add steps" }).click(); await p.locator("[data-day-panel] input").first().fill("99999"); await p.locator("[data-day-panel] input[aria-label=Note]").fill(LONG_WORD + LONG_WORD) }, wait: 400 },
      { name: "day-note-saved", kind: "navigate", run: async (p) => p.locator("[data-day-panel] form").getByRole("button", { name: "Add steps" }).click(), wait: 1200 },
    ],
  },
]

function jobs() {
  const out = []
  const themes = ["light", "dark"]
  for (const pass of PASSES) {
    // The classic pass is about room for the bars, which the theme does not change: light only.
    const passThemes = pass === "classic" ? ["light"] : themes
    const scenarios = QUICK ? ["idle", "running", "disconnected", "empty"] : SCENARIOS
    for (const theme of passThemes) {
      for (const s of scenarios) {
        for (const [view, hash] of LIVE_VIEWS) out.push({ pass, theme, flow: resting(`${view}@${s}`, `/?mock=${s}${hash}`, both) })
        out.push({ pass, theme, flow: resting(`mini@${s}`, `/?view=mini&mock=${s}`, [MINI]) })
      }
      for (const s of ["idle", "running", "empty", "unreachable"]) for (const [view, hash] of HISTORY_VIEWS) out.push({ pass, theme, flow: resting(`${view}@${s}`, `/?mock=${s}${hash}`, both) })
      for (const flow of FLOWS) out.push({ pass, theme, flow })
      if (!QUICK) for (const flow of EDGE) out.push({ pass, theme, flow })
      if (pass === "classic") for (const flow of GROWING) out.push({ pass, theme, flow })
    }
  }
  return out
    .flatMap((j) => j.flow.viewports.map((viewport) => ({ ...j, viewport })))
    .filter((j) => !ONLY || `${j.flow.name} ${j.pass} ${j.theme} ${j.viewport.name}`.includes(ONLY))
}

// ───────────── Running ─────────────

async function runJob(browser, job, results) {
  const { pass, theme, flow, viewport } = job
  const context = await browser.newContext({ viewport, deviceScaleFactor: 2, colorScheme: theme, reducedMotion: "no-preference", locale: flow.locale ?? "en-US" })
  await context.addInitScript({ content: silence })
  await context.addInitScript(probes)
  if (pass === "classic") await context.addInitScript(classicBars)
  if (viewport === MINI) await context.addInitScript(miniMaterial)
  const page = await context.newPage()
  const errors = []
  page.on("pageerror", (e) => errors.push(`page error: ${e.message}`))
  page.on("console", (m) => {
    // The scenarios that cut the app off log their failed requests on purpose.
    if (m.type() === "error" && !/unreachable|noaccess/.test(flow.url) && !/Failed to load resource/.test(m.text())) errors.push(`console error: ${m.text().slice(0, 200)}`)
  })
  const dir = join(OUT, pass, `${viewport.name}-${theme}`)
  mkdirSync(dir, { recursive: true })
  // The screenshot comes first: the focus check focuses every control, which pops tooltips.
  const shoot = async (stepName) => {
    const file = join(dir, `${flow.name.replace(/[^\w@-]+/g, "_")}--${stepName}.png`)
    await page.screenshot({ path: file }).catch(() => {})
    return file
  }
  const record = (stepName, file, findings) => {
    results.push({ pass, theme, viewport: viewport.name, flow: flow.name, step: stepName, findings: [...findings, ...errors.splice(0)], shot: file })
  }
  // After the focus check: let the tooltips it popped close again before the next step is measured.
  const calm = async () => {
    await page.mouse.move(1, 1)
    await page.waitForTimeout(250)
    await page.evaluate(() => window.__audit.settle())
  }
  try {
    await page.goto(BASE + flow.url)
    await page.waitForSelector("#root > *", { timeout: 10_000 })
    // A key press first, so that focusing a control shows its keyboard ring (:focus-visible), as for a Tab.
    await page.keyboard.press("Shift")
    await page.waitForTimeout(1800)
    await page.evaluate(() => window.__audit.settle())
    const restShot = await shoot("rest")
    const restFindings = await page.evaluate(() => window.__audit.check())
    // On a Mac set to another language the page still reads English: "12,500" and "3.2", never "12.500" or "3,2".
    if (flow.locale) restFindings.push(...(await page.evaluate(() => {
      const text = document.getElementById("root")?.innerText ?? ""
      return [...text.matchAll(/\b\d{1,3}\.\d{3}\b|\b\d+,\d{1,2}\b(?!\d)|\b(?:Mo|Di|Mi|Do|Fr|Sa|So)\.|\b(?:Montag|Dienstag|Januar|Februar|März|Mai|Juni|Juli|Oktober|Dezember)\b/g)].map((m) => `not English: "${m[0]}"`)
    })))
    record("rest", restShot, restFindings)
    await calm()
    for (const step of flow.steps) {
      const measured = step.kind !== "navigate"
      if (measured) await page.evaluate(() => window.__audit.mark())
      let findings = []
      try {
        await step.run(page)
      } catch (error) {
        findings.push(`step failed: ${error.message.split("\n")[0]}`)
      }
      await page.waitForTimeout(step.wait ?? 600)
      await page.evaluate(() => window.__audit.settle())
      if (measured) findings.push(...(await page.evaluate((allow) => window.__audit.shifts(allow), [...(flow.allow ?? []), ...(step.allow ?? [])])))
      // Focus would close an open popup: rings are checked where nothing floats.
      const floating = await page.evaluate(() => !!document.querySelector("[role=dialog], [role=alertdialog], [role=menu], [data-slot=tooltip-content], [data-slot=popover-content]"))
      const file = await shoot(step.name)
      findings.push(...(await page.evaluate((focus) => window.__audit.check({ focus }), !floating)))
      record(step.name, file, findings)
      if (!floating) await calm()
    }
  } catch (error) {
    results.push({ pass, theme, viewport: viewport.name, flow: flow.name, step: "load", findings: [`could not run: ${error.message.split("\n")[0]}`], shot: null })
  } finally {
    await context.close()
  }
}

const all = jobs()
console.log(`ui-audit: ${all.length} runs against ${BASE}, passes ${PASSES.join(" + ")}, screenshots in ${OUT}`)
const results = []
let next = 0
let done = 0
// One browser per worker. A WebKit that stops answering (a screenshot or an evaluate that never returns, seen on a busy
// Mac after some dozens of runs) would hold its worker for ever and then every new page: give each run 3 minutes,
// record it, and carry on in a fresh browser.
await Promise.all(
  Array.from({ length: WORKERS }, async () => {
    let browser = await webkit.launch()
    while (next < all.length) {
      const job = all[next++]
      let timer
      const timedOut = new Promise((resolve) => (timer = setTimeout(() => resolve("timeout"), 180_000)))
      const outcome = await Promise.race([runJob(browser, job, results), timedOut])
      clearTimeout(timer)
      if (outcome === "timeout") {
        console.log(`  timed out, new browser: ${job.pass} ${job.theme} ${job.viewport.name} ${job.flow.name}`)
        results.push({ pass: job.pass, theme: job.theme, viewport: job.viewport.name, flow: job.flow.name, step: "load", findings: ["timed out after 3 minutes"], shot: null })
        const stuck = browser
        void Promise.race([stuck.close(), new Promise((resolve) => setTimeout(resolve, 5000))])
        browser = await webkit.launch()
      }
      done++
      if (done % 20 === 0) console.log(`  ${done}/${all.length}`)
    }
    await Promise.race([browser.close(), new Promise((resolve) => setTimeout(resolve, 10_000))])
  }),
)

mkdirSync(OUT, { recursive: true })
writeFileSync(join(OUT, "report.json"), JSON.stringify(results, null, 2))
const failed = results.filter((r) => r.findings.length)
for (const r of failed) {
  console.log(`\n✗ [${r.pass} ${r.viewport} ${r.theme}] ${r.flow} › ${r.step}\n    ${r.findings.slice(0, 12).join("\n    ")}${r.findings.length > 12 ? `\n    … ${r.findings.length - 12} more` : ""}\n    ${r.shot ?? ""}`)
}
console.log(`\nui-audit: ${results.length} states checked, ${failed.length} with findings.`)
process.exit(failed.length ? 1 : 0)
