/**
 * The live state: one AppState for the whole page, kept fresh from GET /api/events and read by every live view
 * through useAppState().
 *
 * The stream needs the access header, so it is read with fetch and a ReadableStream (EventSource cannot send
 * headers). While the stream is down it reconnects with backoff, and GET /api/state is polled every 2 s so the page
 * never goes stale. Eight seconds without any answer marks the app unreachable, and the views grey their controls.
 * It runs only while something is subscribed and not paused (the menu bar popover pauses it while it is hidden).
 */
import { useSyncExternalStore } from "react"

import { accessHeaders, api, NoAccess, problemOf } from "@/lib/api"
import type { AppState } from "@/lib/api-types"

export type Link =
  /** No answer yet since the page opened. */
  | "connecting"
  /** The event stream is open. */
  | "live"
  /** The stream is down, the state is polled. */
  | "polling"
  /** Nothing has answered for 8 s. */
  | "unreachable"
  /** The app refused the page's access token (401). */
  | "noAccess"

export interface LiveState {
  /** The last AppState received; null until the first answer. Kept while unreachable, so views can grey it out. */
  app: AppState | null
  link: Link
  /** True when the app is not answering or refused us: controls must be disabled. */
  offline: boolean
}

const UNREACHABLE_AFTER_MS = 8000
const POLL_MS = 2000
// A stream that stays open but silent is fine while nothing is connected (the app only pushes on change), but a
// hung app would look the same; after this long without an event the state is fetched once to prove it is alive.
const QUIET_CHECK_MS = 15_000
const BACKOFF_MS = [500, 1000, 2000, 4000, 8000]

let snapshot: LiveState = { app: null, link: "connecting", offline: false }
const listeners = new Set<() => void>()

let running = false
let paused = false
let streamAbort: AbortController | null = null
let streamOpen = false
let failures = 0
let lastAnswerAt = Date.now()
let reconnectTimer: ReturnType<typeof setTimeout> | undefined
let pollTimer: ReturnType<typeof setInterval> | undefined
let watchTimer: ReturnType<typeof setInterval> | undefined

function publish(next: Partial<LiveState>) {
  const merged = { ...snapshot, ...next }
  merged.offline = merged.link === "unreachable" || merged.link === "noAccess"
  if (merged.app === snapshot.app && merged.link === snapshot.link) return
  snapshot = merged
  for (const listener of listeners) listener()
}

const answerListeners = new Set<(at: number) => void>()

function answered(app?: AppState) {
  lastAnswerAt = Date.now()
  for (const listener of answerListeners) listener(lastAnswerAt)
  publish({ app: app ?? snapshot.app, link: streamOpen ? "live" : "polling" })
}

/**
 * Calls `listener` on every answer from the app, a state or the stream's 15 s heartbeat, before the state (if any)
 * is published. A quiet but healthy stream publishes nothing, so this is how a page tells "nothing changed" from
 * "nothing was heard" (the sound cues' baseline). Returns the unsubscribe.
 */
export function onAppAnswer(listener: (at: number) => void): () => void {
  answerListeners.add(listener)
  return () => answerListeners.delete(listener)
}

function refused() {
  publish({ link: "noAccess" })
}

/** Fetches the state now, outside the stream: after a command, and while the stream is down. */
export async function refreshAppState(): Promise<void> {
  try {
    answered(await api.state())
  } catch (error) {
    if (error instanceof NoAccess) refused()
  }
}

async function openStream() {
  const abort = new AbortController()
  streamAbort = abort
  try {
    const response = await fetch("/api/events", { headers: { ...accessHeaders(), Accept: "text/event-stream" }, signal: abort.signal })
    if (!response.ok) throw await problemOf(response)
    if (!response.body) throw new Error("The event stream has no body.")
    streamOpen = true
    failures = 0
    stopPolling()
    answered()
    await readEvents(response.body, abort.signal)
  } catch (error) {
    if (error instanceof NoAccess) refused()
  } finally {
    streamOpen = false
    if (streamAbort === abort) streamAbort = null
  }
  if (abort.signal.aborted || !running) return
  // The stream ended or failed: poll while it is away, and try it again a bit later each time.
  startPolling()
  const delay = BACKOFF_MS[Math.min(failures, BACKOFF_MS.length - 1)]
  failures++
  reconnectTimer = setTimeout(() => void openStream(), delay)
}

/** Reads "event: state" blocks off the stream until it ends. Other events are ignored, so the app can add some. */
async function readEvents(body: ReadableStream<Uint8Array>, signal: AbortSignal) {
  const reader = body.getReader()
  const decoder = new TextDecoder()
  let buffer = ""
  try {
    while (!signal.aborted) {
      const { value, done } = await reader.read()
      if (done) return
      buffer += decoder.decode(value, { stream: true }).replace(/\r\n?/g, "\n")
      let end: number
      while ((end = buffer.indexOf("\n\n")) >= 0) {
        const block = buffer.slice(0, end)
        buffer = buffer.slice(end + 2)
        handleBlock(block)
      }
    }
  } finally {
    reader.releaseLock()
  }
}

function handleBlock(block: string) {
  let event = "message"
  const data: string[] = []
  for (const line of block.split("\n")) {
    if (line.startsWith(":")) continue
    const colon = line.indexOf(":")
    const field = colon < 0 ? line : line.slice(0, colon)
    const value = colon < 0 ? "" : line.slice(colon + 1).replace(/^ /, "")
    if (field === "event") event = value
    else if (field === "data") data.push(value)
  }
  // A comment or keep-alive is an answer too.
  if (event !== "state" || data.length === 0) return answered()
  try {
    answered(JSON.parse(data.join("\n")) as AppState)
  } catch {
    answered()
  }
}

function startPolling() {
  if (pollTimer !== undefined) return
  void refreshAppState()
  pollTimer = setInterval(() => void refreshAppState(), POLL_MS)
}

function stopPolling() {
  clearInterval(pollTimer)
  pollTimer = undefined
}

function watch() {
  const silent = Date.now() - lastAnswerAt
  if (silent > UNREACHABLE_AFTER_MS && snapshot.link !== "noAccess" && !streamOpen) publish({ link: "unreachable" })
  if (streamOpen && silent > QUIET_CHECK_MS) {
    // Proves the app is alive; if it is not, the stream is dropped so the reconnect-and-poll path takes over.
    api.state().then(answered, () => streamAbort?.abort())
  }
}

function start() {
  if (running) return
  running = true
  lastAnswerAt = Date.now()
  void refreshAppState()
  void openStream()
  watchTimer = setInterval(watch, 1000)
}

function stop() {
  running = false
  streamAbort?.abort()
  streamAbort = null
  clearTimeout(reconnectTimer)
  stopPolling()
  clearInterval(watchTimer)
}

function sync() {
  if (listeners.size > 0 && !paused) start()
  else stop()
}

function subscribe(listener: () => void) {
  listeners.add(listener)
  sync()
  return () => {
    listeners.delete(listener)
    sync()
  }
}

/**
 * Stops (true) or resumes (false) the live updates without unsubscribing: the menu bar popover pauses while it is
 * hidden, so a closed popover costs nothing. Resuming fetches the state at once.
 */
export function setLivePaused(value: boolean) {
  if (paused === value) return
  paused = value
  sync()
}

/** The live state. Every live view reads this one hook; it re-renders on every pushed state (about once a second). */
export function useAppState(): LiveState {
  return useSyncExternalStore(subscribe, () => snapshot)
}
