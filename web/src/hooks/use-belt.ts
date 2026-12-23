import { useLayoutEffect, useRef, useState } from "react"
import { toast } from "sonner"

import { useSaveSettings, useSettings } from "@/hooks/use-settings"
import { api, ApiError } from "@/lib/api"
import type { BeltState, Capabilities } from "@/lib/api-types"
import { refreshAppState, type LiveState } from "@/lib/live-state"
import { heldSpeed } from "@/lib/speed-trail"
import { cue } from "@/lib/sound/cues"
import { keyRepeating } from "@/lib/sound/sound"

export type BeltCommand = "connect" | "disconnect" | "start" | "pause" | "end"

/** What the speed readout shows and what changing it does. */
export type SpeedMode =
  /** The belt moves: changes go to the treadmill. */
  | "belt"
  /** The belt is still with no walk open: changes set the speed the next walk starts at (Settings.startSpeedKmh). */
  | "start"
  /** A walk is on hold: the treadmill resumes at its own speed, so the readout only shows it. */
  | "paused"
  /** Nothing to control. */
  | "none"

export interface BeltControls {
  /** The belt's state from telemetry; null while no treadmill is connected. */
  belt: BeltState | null
  /** Starting, running or slowing down. */
  moving: boolean
  /** A walk is being recorded (running or on hold). */
  sessionOpen: boolean
  /** Connected, but the pad stopped answering: the numbers shown are the last ones heard. Commands still go out,
   * since the link is up (the app drops it after 20 s and reconnects). */
  stale: boolean
  caps: Capabilities | null
  /** The command waiting for the app's answer. Commands are one at a time. */
  busy: BeltCommand | null
  can: { start: boolean; pause: boolean; end: boolean; speed: boolean; connect: boolean }
  /** The speed to show, in km/h: a change the user just asked for until the treadmill reports it, then telemetry.
   * Null when there is nothing to show (no start speed set, nothing connected). */
  speed: number | null
  speedMode: SpeedMode
  /** A speed change is on its way to the belt. */
  speedPending: boolean
  /** Why the speed cannot be changed now, for a tip on the dimmed controls; null when it can, or when the reason
   * is not the belt (nothing connected, offline, a command on its way). */
  speedHint: string | null
  run: (command: BeltCommand) => Promise<void>
  /** Start, or pause when moving: the one big button and the Space key. */
  toggle: () => void
  /** Sets the speed. `commit: false` only moves the readout (a slider being dragged); the change is sent on commit.
   * `preset` sounds as a run up or down to it. */
  setSpeed: (kmh: number, options?: { commit?: boolean; preset?: boolean }) => void
  /** One device step faster (1) or slower (-1). */
  nudge: (direction: 1 | -1) => void
}

// How long an asked-for speed is shown before telemetry wins anyway (the treadmill refused it, or someone used the
// handset remote meanwhile).
const SPEED_PATIENCE_MS = 4000
// A held key (↑ / ↓, or an arrow on the slider) repeats about 30 times a second: the readout follows every repeat,
// but the treadmill is asked at most this often, the latest speed last.
const HELD_KEY_SEND_MS = 250

/** How long a speed asked for by a held key must wait before it is sent; 0 to send it now. */
function heldKeyDelay(lastSentAt: number): number {
  return keyRepeating() ? Math.max(0, HELD_KEY_SEND_MS - (Date.now() - lastSentAt)) : 0
}

/**
 * The treadmill's controls for a view: commands with an in-flight guard and the server's reason as a toast, and the
 * speed with optimistic changes that re-sync from telemetry (the handset remote can change it too).
 *
 *   const live = useAppState()
 *   const belt = useBelt(live)
 *   <Button disabled={!belt.can.start} onClick={belt.toggle}>…
 */
export function useBelt(live: LiveState): BeltControls {
  const settings = useSettings().data
  const saveSettings = useSaveSettings()
  const [busy, setBusy] = useState<BeltCommand | null>(null)
  const [asked, setAsked] = useState<{ kmh: number; at: number } | null>(null)
  const [dragging, setDragging] = useState<number | null>(null)
  // Clicks can outrun the answers: only the answer to the latest request may replace what was asked.
  const latestSpeedRequest = useRef(0)
  const lastSpeedSend = useRef(-Infinity)
  const heldKeySend = useRef<ReturnType<typeof setTimeout> | null>(null)

  const app = live.app
  const connected = app?.connection.phase === "connected"
  const device = connected ? app.connection.device : null
  const caps = device?.capabilities ?? null
  const telemetry = connected ? app.telemetry : null
  const belt = telemetry?.state ?? null
  const moving = belt === "starting" || belt === "running" || belt === "stopping"
  const sessionOpen = !!app?.session
  const stale = connected && app.connection.stale
  const ready = connected && !live.offline && busy === null
  const bluetoothOk = !app || app.bluetooth === "poweredOn" || app.bluetooth === "unknown"

  const speedMode: SpeedMode = !connected || !caps?.canSetSpeed ? "none" : moving ? "belt" : sessionOpen || belt === "paused" ? "paused" : "start"
  const step = caps?.speedStepKmh ?? 0.1
  const nowMs = app ? Date.parse(app.now) : 0
  const told = telemetry?.speedKmh ?? 0
  const waiting = speedMode === "belt" && asked !== null && nowMs - asked.at < SPEED_PATIENCE_MS && Math.abs(told - asked.kmh) >= step / 2
  // What a pause holds is the speed the belt last walked at, not the trail's last point (that is the slow-down, "1.3"
  // after walking at 4.9): kept from the readings while it runs, per walk; after a reload, read back from the trail.
  const sessionId = app?.session?.id ?? null
  const [walked, setWalked] = useState<{ session: number; kmh: number } | null>(null)
  if (sessionId !== null && belt === "running" && told > 0 && (walked?.session !== sessionId || walked.kmh !== told)) setWalked({ session: sessionId, kmh: told })
  const lastSpeed = (walked && walked.session === sessionId ? walked.kmh : null) ?? heldSpeed(app?.session?.speedTrail ?? [])
  const fromBelt = waiting && asked ? asked.kmh : belt === "starting" && asked ? asked.kmh : told
  const speed =
    dragging ??
    (speedMode === "belt" ? fromBelt : speedMode === "start" ? (settings?.startSpeedKmh ?? null) : speedMode === "paused" ? lastSpeed : null)

  // The app sends a speed only while the belt counts down or runs (409 otherwise: paused, slowing down, no reading
  // yet). Still with no walk open, a change is the next walk's start speed, a setting, which it always takes.
  const speedTakes = speedMode === "start" || (speedMode === "belt" && (belt === "starting" || belt === "running"))
  const can = {
    start: ready && !!caps?.canStart && (belt === "idle" || belt === "paused"),
    pause: ready && !!caps?.canPause && (belt === "running" || belt === "starting"),
    end: ready && sessionOpen,
    speed: connected && !live.offline && !!caps?.canSetSpeed && busy === null && speedTakes,
    connect: !live.offline && busy === null && bluetoothOk && (app?.connection.phase === "disconnected" || app?.connection.phase === "reconnecting"),
  }

  const speedHint =
    !connected || live.offline || !caps?.canSetSpeed || speedTakes ? null : belt === "stopping" ? "The belt is slowing down" : "Start the belt to change the speed"

  // What a speed sent later (a held key's last repeat) must check: the render it was asked in may be gone by then.
  const current = useRef({ canSpeed: can.speed, speedMode })
  useLayoutEffect(() => {
    current.current = { canSpeed: can.speed, speedMode }
  })

  async function run(command: BeltCommand) {
    if (busy) return
    cue.command(command)
    setBusy(command)
    try {
      await api[command]()
      await refreshAppState()
    } catch (error) {
      toast.error((error as Error).message)
    } finally {
      setBusy(null)
    }
  }

  function toggle() {
    if (can.pause) void run("pause")
    else if (can.start) void run("start")
  }

  const clamp = (kmh: number) => {
    const min = caps?.minSpeedKmh ?? 0
    const max = caps?.maxSpeedKmh ?? 99
    return Math.round(Math.min(max, Math.max(min, Math.round(kmh / step) * step)) * 100) / 100
  }

  function setSpeed(kmh: number, { commit = true, preset = false }: { commit?: boolean; preset?: boolean } = {}) {
    if (!can.speed) return
    const next = clamp(kmh)
    if (caps) cue.speed(next, speed, caps, settings?.units ?? "metric", { change: !commit ? "drag" : preset ? "preset" : "commit", startMode: speedMode === "start" })
    if (!commit) {
      setDragging(next)
      return
    }
    if (heldKeySend.current !== null) clearTimeout(heldKeySend.current)
    heldKeySend.current = null
    const delay = heldKeyDelay(lastSpeedSend.current)
    if (delay > 0) {
      setDragging(next)
      heldKeySend.current = setTimeout(() => sendSpeed(next), delay)
      return
    }
    sendSpeed(next)
  }

  function sendSpeed(next: number) {
    heldKeySend.current = null
    setDragging(null)
    // The belt paused or began to slow down while a key was held: the readout goes back, nothing is sent.
    if (!current.current.canSpeed) return
    lastSpeedSend.current = Date.now()
    if (current.current.speedMode === "start") {
      saveSettings.mutate({ startSpeedKmh: next })
      return
    }
    setAsked({ kmh: next, at: Date.now() })
    const request = ++latestSpeedRequest.current
    api.setSpeed(next).then(
      (applied) => {
        if (request === latestSpeedRequest.current) setAsked({ kmh: applied.kmh, at: Date.now() })
      },
      (error: Error) => {
        if (request === latestSpeedRequest.current) setAsked(null)
        // The belt paused (the remote, a race with the last reading) as the speed went out: the app answers 409 and
        // the readout goes back. One message however many changes were on their way, and one nope with it.
        if (error instanceof ApiError && error.status === 409) toast.error(error.message, { id: "speed-refused" })
        else toast.error(error.message, { id: "speed-failed" })
      },
    )
  }

  function nudge(direction: 1 | -1) {
    const base = speed ?? caps?.minSpeedKmh ?? 0
    setSpeed(speed === null && direction === 1 ? base : base + direction * step)
  }

  return { belt, moving, sessionOpen, stale, caps, busy, can, speed, speedMode, speedPending: waiting, speedHint, run, toggle, setSpeed, nudge }
}
