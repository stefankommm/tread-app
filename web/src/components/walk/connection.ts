import type { StateTone } from "@/components/ui/state-dot"
import { formatSpeed, type Units } from "@/lib/format"
import type { LiveState } from "@/lib/live-state"

export interface ConnectionWords {
  tone: StateTone
  /** The dot breathes: something is moving or being tried. */
  pulse: boolean
  /** Who or what: the device's name, or the state in a few words. */
  title: string
  /** What it is doing, when there is more to say ("Walking · 3.2 km/h", "Ready"). */
  detail: string | null
}

/**
 * The connection and the belt in a few neutral words with a state tone, the same everywhere (the sidebar's
 * connection row, the Today header, the menu bar view).
 */
export function describeConnection(live: LiveState, units: Units): ConnectionWords {
  if (live.link === "noAccess") return { tone: "destructive", pulse: false, title: "No access", detail: "Open Tread from its window" }
  if (live.link === "unreachable") return { tone: "destructive", pulse: false, title: "Tread is not answering", detail: null }
  const app = live.app
  if (!app) return { tone: "neutral", pulse: true, title: "Starting", detail: null }
  const { phase, device } = app.connection
  // A treadmill that is connected works whatever Bluetooth says (a driver that needs no radio, such as the virtual one).
  if (phase !== "connected") {
    if (app.bluetooth === "poweredOff") return { tone: "warning", pulse: false, title: "Bluetooth is off", detail: null }
    if (app.bluetooth === "unauthorized") return { tone: "warning", pulse: false, title: "Bluetooth not allowed", detail: null }
    if (app.bluetooth === "unsupported") return { tone: "destructive", pulse: false, title: "No Bluetooth on this Mac", detail: null }
  }
  switch (phase) {
    case "scanning":
      return { tone: "live", pulse: true, title: "Looking for a treadmill", detail: null }
    case "connecting":
      return { tone: "live", pulse: true, title: device ? `Connecting to ${device.name}` : "Connecting", detail: null }
    case "reconnecting":
      return { tone: "warning", pulse: true, title: device?.name ?? "Treadmill", detail: "Reconnecting" }
    case "disconnected":
      return { tone: "neutral", pulse: false, title: "Not connected", detail: app.connection.problem ? "Could not connect" : null }
  }
  const t = app.telemetry
  const name = device?.name ?? "Treadmill"
  // Still connected, but nothing heard for a few seconds: the numbers on screen are the last ones, not live.
  if (app.connection.stale) return { tone: "warning", pulse: true, title: name, detail: "Not answering" }
  switch (t?.state) {
    case "starting":
      return { tone: "live", pulse: true, title: name, detail: t.countdownSeconds ? `Starting in ${t.countdownSeconds}` : "Starting" }
    case "running":
      return { tone: "live", pulse: true, title: name, detail: `Walking · ${formatSpeed(t.speedKmh, units)}` }
    case "stopping":
      return { tone: "live", pulse: true, title: name, detail: "Slowing down" }
    case "paused":
      return { tone: "live", pulse: false, title: name, detail: "Paused" }
    case "idle":
      return { tone: "live", pulse: false, title: name, detail: "Ready" }
    default:
      return { tone: "live", pulse: false, title: name, detail: "Connected" }
  }
}
