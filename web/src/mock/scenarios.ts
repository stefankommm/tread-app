/** The mock's starting points, picked with ?mock=<name> in the page address. README.md lists them. */
import type { BluetoothState, ConnectionPhase, Settings } from "@/lib/api-types"

export interface ScenarioSetup {
  bluetooth: BluetoothState
  connected: boolean
  phase?: ConnectionPhase
  problem: string | null
  belt: "idle" | "running" | "paused"
  /** Today's steps before any walk the scenario starts with; null keeps the generated day. */
  todaySteps: number | null
  /** No history, no devices, no imports: the first run. */
  empty: boolean
  failConnect: boolean
  /** The app stops answering after this many ms. */
  dieAfterMs: number | null
  /** Every request is refused with 401. */
  noAccess: boolean
  /** The pad answers about its beep and auto-pause switches (the URTM028 does not). */
  switches: boolean
  /** The pad reports the energy burned. */
  reportsEnergy: boolean
  /** The pad stops answering after this many ms, while the link stays up (Connection.stale). */
  staleAfterMs: number | null
}

const base: ScenarioSetup = {
  bluetooth: "poweredOn",
  connected: true,
  problem: null,
  belt: "idle",
  todaySteps: 6412,
  empty: false,
  failConnect: false,
  dieAfterMs: null,
  noAccess: false,
  switches: true,
  reportsEnergy: true,
  staleAfterMs: null,
}

export const SCENARIOS = {
  /** Connected, belt still, about two thirds of the goal. The default. */
  idle: base,
  /** A 24-minute walk at 3.2 km/h under way. */
  running: { ...base, belt: "running", todaySteps: 5120 },
  /** A walk on hold: the belt stopped, the session still open. */
  paused: { ...base, belt: "paused", todaySteps: 5120 },
  /** Nothing connected; Connect finds the pad after scanning and connecting. */
  disconnected: { ...base, connected: false },
  /** Nothing connected; Connect scans and gives up with a problem. */
  "connect-fails": { ...base, connected: false, failConnect: true },
  /** The link dropped and the app is trying to get it back. */
  reconnecting: { ...base, connected: false, phase: "reconnecting" },
  /** Over the goal for the day. */
  "goal-met": { ...base, todaySteps: 12_840 },
  /** First run: no history, no devices, nothing imported. */
  empty: { ...base, connected: false, todaySteps: 0, empty: true },
  "bluetooth-off": { ...base, connected: false, bluetooth: "poweredOff", problem: "Bluetooth is off." },
  /** macOS has not allowed Tread to use Bluetooth. */
  unauthorized: { ...base, connected: false, bluetooth: "unauthorized", problem: "Tread may not use Bluetooth." },
  /** The app answers at first, then stops (it quit or hangs). */
  unreachable: { ...base, belt: "running", todaySteps: 5120, dieAfterMs: 2500 },
  /** The page was opened without its access token. */
  noaccess: { ...base, noAccess: true },
  /** A walk under way, then after 3 s the pad stops answering while the link stays up. */
  stale: { ...base, belt: "running", todaySteps: 5120, staleAfterMs: 3000 },
  /** Connected to a pad that does not answer about its switches, as the URTM028. */
  "no-switches": { ...base, switches: false },
  /** A walk on a pad that reports no energy. */
  "no-energy": { ...base, belt: "running", todaySteps: 5120, reportsEnergy: false },
} satisfies Record<string, ScenarioSetup>

export type ScenarioName = keyof typeof SCENARIOS

/** Trot, the other walking pad app, as ?trot=<name> shows it (with any scenario). README.md lists them. */
export type TrotScenario =
  /** Not on this Mac (the default). */
  | "none"
  /** On this Mac and running, holding the pad, with 10 walks on one day to import. */
  | "running"
  /** On this Mac, not running, with the same walks to import. */
  | "found"
  /** As "found", with the walks already imported. */
  | "imported"

export function trotFromAddress(): TrotScenario {
  const asked = new URLSearchParams(location.search).get("trot")
  return asked === "running" || asked === "found" || asked === "imported" ? asked : "none"
}

export function scenarioFromAddress(): { name: ScenarioName; setup: ScenarioSetup } {
  const asked = new URLSearchParams(location.search).get("mock") ?? "idle"
  const name = (asked in SCENARIOS ? asked : "idle") as ScenarioName
  // ?steps=123456 sets today's total, for trying long numbers in every view.
  const steps = Number(new URLSearchParams(location.search).get("steps"))
  const setup: ScenarioSetup = SCENARIOS[name]
  return { name, setup: steps > 0 && !setup.empty ? { ...setup, todaySteps: steps } : setup }
}

/** ?goal=500, ?units=imperial and ?week=sunday start the mock with those settings. */
export function settingsFromAddress(settings: Settings): Settings {
  const query = new URLSearchParams(location.search)
  const goal = Number(query.get("goal"))
  return {
    ...settings,
    ...(goal >= 100 ? { dailyStepGoal: goal } : {}),
    ...(query.get("units") === "imperial" ? { units: "imperial" } : {}),
    ...(query.get("week") === "sunday" ? { weekStartsOn: "sunday" } : {}),
  }
}
