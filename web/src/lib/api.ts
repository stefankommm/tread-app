/** The app's local API (src/Tread.App). Shapes and routes: ./api-types.ts. Same plumbing as the Confirmator's. */
import type {
  AppState,
  DayDetailResponse,
  DaysResponse,
  DeviceProfile,
  DeviceProfileUpdate,
  DevicesResponse,
  ImportBatch,
  InclineInfo,
  MaintenanceEntry,
  MaintenanceEntryInput,
  MaintenanceResponse,
  ManualEntry,
  Problem,
  SavedDevice,
  SessionDetail,
  SessionSummary,
  Settings,
  SourcesResponse,
  Stats,
  SwitchesResponse,
  SwitchId,
  TrotStatus,
} from "@/lib/api-types"

/** Any answer that is not 2xx. `message` is the server's Problem text, in words for the user. */
export class ApiError extends Error {
  readonly status: number
  constructor(status: number, message: string) {
    super(message)
    this.name = "ApiError"
    this.status = status
  }
}

/** The app refused the page (401): it was not opened through its access link, or the app was started again since. */
export class NoAccess extends ApiError {
  constructor(message: string) {
    super(401, message)
    this.name = "NoAccess"
  }
}

const ACCESS_KEY = "tread-access"
export const ACCESS_HEADER = "X-Tread-Access"

/**
 * The access token, from the address the page was opened with (…/#access=<token>). It is taken out of the address
 * at once (keeping the path and the ?shell= / ?view= query) and kept for this window only, so a reload still works.
 * Sent as a header, never a cookie: a cookie would also go to every other web server on 127.0.0.1.
 */
function takeAccess(): string | null {
  const offered = new URLSearchParams(location.hash.slice(1)).get("access")
  if (offered) {
    history.replaceState(null, "", location.pathname + location.search)
    try {
      sessionStorage.setItem(ACCESS_KEY, offered)
    } catch {
      // No storage: the token holds until the page is reloaded.
    }
    return offered
  }
  try {
    return sessionStorage.getItem(ACCESS_KEY)
  } catch {
    return null
  }
}

let access = takeAccess()
// The access link pasted into a tab that already shows the page changes only the part after the #: no reload.
window.addEventListener("hashchange", () => {
  access = takeAccess() ?? access
})

/** The headers every /api call carries. Exported for the event stream, which is read with fetch too. */
export function accessHeaders(): Record<string, string> {
  return access ? { [ACCESS_HEADER]: access } : {}
}

/** Turns a non-2xx answer into an ApiError carrying the server's Problem message. */
export async function problemOf(response: Response): Promise<ApiError> {
  let message = `The app answered ${response.status}.`
  try {
    const problem = (await response.json()) as Partial<Problem>
    if (problem.message) message = problem.message
  } catch {
    // No JSON body: the status is all there is.
  }
  return response.status === 401 ? new NoAccess(message) : new ApiError(response.status, message)
}

type Body = { json: unknown } | { form: FormData }

async function request<T>(method: string, path: string, body?: Body, timeoutMs?: number): Promise<T> {
  const headers = accessHeaders()
  let payload: BodyInit | undefined
  if (body && "json" in body) {
    headers["Content-Type"] = "application/json"
    payload = JSON.stringify(body.json)
  } else if (body) {
    payload = body.form
  }
  const response = await fetch("/api" + path, {
    method,
    headers,
    body: payload,
    signal: AbortSignal.timeout(timeoutMs ?? (method === "GET" ? 5000 : 30000)),
  })
  if (!response.ok) throw await problemOf(response)
  return (response.status === 204 ? undefined : await response.json()) as T
}

const get = <T>(path: string) => request<T>("GET", path)
const post = <T = void>(path: string, json?: unknown) => request<T>("POST", path, json === undefined ? undefined : { json })
const put = <T>(path: string, json: unknown) => request<T>("PUT", path, { json })
const patch = <T>(path: string, json: unknown) => request<T>("PATCH", path, { json })
const del = (path: string) => request<void>("DELETE", path)

/** One typed function per route of the contract (api-types.ts, header). */
export const api = {
  state: () => get<AppState>("/state"),

  connect: (target?: { deviceId?: number; candidate?: { driverId: string; deviceId: string } }) =>
    post("/treadmill/connect", target ?? {}),
  disconnect: () => post("/treadmill/disconnect"),
  start: () => post("/treadmill/start"),
  pause: () => post("/treadmill/pause"),
  end: () => post("/treadmill/end"),
  setSpeed: (kmh: number) => put<{ kmh: number }>("/treadmill/speed", { kmh }),
  switches: () => get<SwitchesResponse>("/treadmill/switches"),
  setSwitch: (id: SwitchId, on: boolean) => put<SwitchesResponse>(`/treadmill/switches/${id}`, { on }),

  devices: () => get<DevicesResponse>("/devices"),
  scan: () => post("/devices/scan"),
  updateDevice: (id: number, change: { name?: string; autoConnect?: boolean }) => patch<SavedDevice>(`/devices/${id}`, change),
  forgetDevice: (id: number) => del(`/devices/${id}`),

  days: (from: string, to: string) => get<DaysResponse>(`/days?from=${from}&to=${to}`),
  day: (date: string) => get<DayDetailResponse>(`/days/${date}`),
  session: (id: number) => get<SessionDetail>(`/sessions/${id}`),
  updateSession: (id: number, change: { note: string | null }) => patch<SessionSummary>(`/sessions/${id}`, change),
  deleteSession: (id: number) => del(`/sessions/${id}`),
  addManualEntry: (entry: { date: string; steps: number; note?: string | null }) => post<ManualEntry>("/manual-entries", entry),
  deleteManualEntry: (id: number) => del(`/manual-entries/${id}`),

  stats: () => get<Stats>("/stats"),
  settings: () => get<Settings>("/settings"),
  saveSettings: (settings: Settings) => put<Settings>("/settings", settings),

  sources: () => get<SourcesResponse>("/sources"),
  /** An Apple Health export (export.zip or export.xml). Big files take a while to read: 10 minutes. */
  importAppleHealth: (file: File) => {
    const form = new FormData()
    form.append("file", file)
    return request<ImportBatch>("POST", "/import/apple-health", { form }, 600_000)
  },
  deleteImportBatch: (id: number) => del(`/import/batches/${id}`),
  setIngest: (enabled: boolean) => put<SourcesResponse>("/sources/apple-health/ingest", { enabled }),
  renewIngestToken: () => post<SourcesResponse>("/sources/apple-health/ingest/token"),

  trot: () => get<TrotStatus>("/trot"),
  /** Reading Trot's database takes a moment for a long history: a minute. */
  importTrot: () => request<ImportBatch>("POST", "/import/trot", undefined, 60_000),

  /** A treadmill's odometer, lubrication and warranty reminders, and its maintenance log. */
  maintenance: (deviceId: number) => get<MaintenanceResponse>(`/devices/${deviceId}/maintenance`),
  /** The use before Tread, entered once; null clears a part. */
  setOdometer: (deviceId: number, beforeTread: { beltHours: number | null; km: number | null }) =>
    put<MaintenanceResponse>(`/devices/${deviceId}/odometer`, beforeTread),
  addMaintenanceEntry: (deviceId: number, entry: MaintenanceEntryInput) => post<MaintenanceEntry>(`/devices/${deviceId}/maintenance/log`, entry),
  updateMaintenanceEntry: (deviceId: number, entryId: number, change: Partial<MaintenanceEntryInput>) =>
    patch<MaintenanceEntry>(`/devices/${deviceId}/maintenance/log/${entryId}`, change),
  deleteMaintenanceEntry: (deviceId: number, entryId: number) => del(`/devices/${deviceId}/maintenance/log/${entryId}`),

  /** A treadmill's profile as it applies, each value from the best source. */
  profile: (deviceId: number) => get<DeviceProfile>(`/devices/${deviceId}/profile`),
  /** Only the fields sent change; null goes back to the driver's or the device's value. */
  saveProfile: (deviceId: number, change: DeviceProfileUpdate) => put<DeviceProfile>(`/devices/${deviceId}/profile`, change),
  /** The user says the manual incline is raised (or not). 409 when the profile has no manual incline. */
  setIncline: (deviceId: number, on: boolean) => put<InclineInfo>(`/devices/${deviceId}/incline`, { on }),
  /** The photo's bytes. It needs the access header, so it is fetched and shown as a blob URL. */
  photo: async (deviceId: number): Promise<Blob> => {
    const response = await fetch(`/api/devices/${deviceId}/photo`, { headers: accessHeaders(), signal: AbortSignal.timeout(15_000) })
    if (!response.ok) throw await problemOf(response)
    return response.blob()
  },
  deletePhoto: (deviceId: number) => del(`/devices/${deviceId}/photo`),

  showMain: () => post("/ui/show-main"),
  quit: () => post("/ui/quit"),
}
