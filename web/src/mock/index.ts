/**
 * The in-browser API for `pnpm dev:mock`: window.fetch answers every /api route of the contract (lib/api-types.ts)
 * from a World, including GET /api/events as a real text/event-stream, so the page runs the same code paths as
 * against the app. Loaded by main.tsx only when VITE_MOCK=1, through a dynamic import, so production builds leave
 * it out.
 *
 * From the console: `treadMock.world.remoteSpeed(4)` acts as the handset remote; `treadMock.world.addFinishedWalk(30, 3)`;
 * `treadMock.world.stepOff()` leaves the belt running with nobody on it (`stepOff(false)` steps back on);
 * `treadMock.world.setSilent(true)` makes the pad stop answering while the link stays up.
 */
import type { Settings } from "@/lib/api-types"
import { isDayKey } from "@/lib/dates"
import { CareProblem } from "./maintenance"
import { scenarioFromAddress } from "./scenarios"
import { MockProblem, World } from "./world"
import { installMockXhr } from "./xhr"

const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } })
const none = () => new Response(null, { status: 204 })
const problem = (status: number, message: string) => json({ message }, status)
const wait = (ms: number) => new Promise((resolve) => setTimeout(resolve, ms))

/**
 * ?fail=<group>[,<group>…]: those requests are refused with a 500 and the app's words, to show each failure path.
 * README.md lists the groups.
 */
const FAIL_GROUPS: Record<string, (method: string, path: string) => boolean> = {
  incline: (m, p) => m === "PUT" && /^\/devices\/\d+\/incline$/.test(p),
  "profile-load": (m, p) => m === "GET" && /^\/devices\/\d+\/profile$/.test(p),
  profile: (m, p) => m === "PUT" && /^\/devices\/\d+\/profile$/.test(p),
  "photo-load": (m, p) => m === "GET" && /^\/devices\/\d+\/photo$/.test(p),
  photo: (m, p) => m !== "GET" && /^\/devices\/\d+\/photo$/.test(p),
  "care-load": (m, p) => m === "GET" && /^\/devices\/\d+\/maintenance$/.test(p),
  care: (m, p) => m !== "GET" && /^\/devices\/\d+\/(odometer|maintenance\/log(\/\d+)?)$/.test(p),
  settings: (m, p) => m === "PUT" && /^\/settings$/.test(p),
}
const FAIL_MESSAGE = "Tread could not do that just now. Try again in a moment."

function failingFromAddress(): ((method: string, path: string) => boolean) | null {
  const groups = (new URLSearchParams(location.search).get("fail") ?? "").split(",").filter((g) => g in FAIL_GROUPS)
  return groups.length ? (m, p) => groups.some((g) => FAIL_GROUPS[g](m, p)) : null
}

export function installMock() {
  const { name, setup } = scenarioFromAddress()
  const failing = failingFromAddress()
  const world = new World(setup)
  const realFetch = window.fetch.bind(window)
  const startedAt = Date.now()
  const dead = () => setup.dieAfterMs !== null && Date.now() - startedAt > setup.dieAfterMs
  // Each open stream and how to stop feeding it.
  const open = new Map<ReadableStreamDefaultController<Uint8Array>, () => void>()
  const encoder = new TextEncoder()

  // When the app "dies", open streams break as a closed socket would.
  if (setup.dieAfterMs !== null) {
    setTimeout(() => {
      for (const [c, stop] of open) {
        stop()
        c.error(new TypeError("network error"))
      }
    }, setup.dieAfterMs)
  }

  function events(signal: AbortSignal | null | undefined): Response {
    let unsubscribe = () => {}
    let controller: ReadableStreamDefaultController<Uint8Array>
    const stop = () => {
      unsubscribe()
      open.delete(controller)
    }
    const body = new ReadableStream<Uint8Array>({
      start(c) {
        controller = c
        open.set(c, stop)
        const send = (state: unknown) => c.enqueue(encoder.encode(`event: state\ndata: ${JSON.stringify(state)}\n\n`))
        send(world.state())
        unsubscribe = world.subscribe(send)
        signal?.addEventListener("abort", () => {
          stop()
          try {
            c.error(new DOMException("The stream was closed.", "AbortError"))
          } catch {
            // Already closed.
          }
        })
      },
      cancel: stop,
    })
    return new Response(body, { status: 200, headers: { "Content-Type": "text/event-stream" } })
  }

  async function route(method: string, path: string, query: URLSearchParams, init: RequestInit | undefined): Promise<Response> {
    const body = () => (typeof init?.body === "string" ? JSON.parse(init.body) : {})
    const id = (pattern: RegExp) => Number(path.match(pattern)?.[1])
    const is = (m: string, p: RegExp) => method === m && p.test(path)

    if (is("GET", /^\/state$/)) return json(world.state())
    if (is("GET", /^\/events$/)) return events(init?.signal)

    if (is("POST", /^\/treadmill\/connect$/)) return (world.connect(), none())
    if (is("POST", /^\/treadmill\/disconnect$/)) return (world.disconnect(), none())
    if (is("POST", /^\/treadmill\/start$/)) return (world.start(), none())
    if (is("POST", /^\/treadmill\/pause$/)) return (world.pause(), none())
    if (is("POST", /^\/treadmill\/end$/)) return (world.end(), none())
    if (is("PUT", /^\/treadmill\/speed$/)) return json(world.setSpeed(Number(body().kmh)))
    if (is("GET", /^\/treadmill\/switches$/)) return json(world.switchStates())
    if (is("PUT", /^\/treadmill\/switches\/\w+$/)) return json(world.setSwitch(path.slice("/treadmill/switches/".length), body().on))

    if (is("GET", /^\/devices$/)) return json(world.devices())
    if (is("POST", /^\/devices\/scan$/)) return (world.scan(), none())
    if (is("PATCH", /^\/devices\/\d+$/)) return json(world.updateDevice(id(/(\d+)$/), body()))
    if (is("DELETE", /^\/devices\/\d+$/)) return (world.forgetDevice(id(/(\d+)$/)), none())

    if (is("GET", /^\/days$/)) {
      const from = query.get("from")
      const to = query.get("to")
      if (!isDayKey(from) || !isDayKey(to) || from > to) return problem(400, "from and to must be days, from first.")
      return json({ days: world.summaries(from, to) })
    }
    if (is("GET", /^\/days\/[\d-]+$/)) {
      const date = path.slice("/days/".length)
      if (!isDayKey(date)) return problem(400, "That is not a day.")
      return json(world.dayDetail(date))
    }
    if (is("GET", /^\/sessions\/\d+$/)) return json(world.sessionDetail(id(/(\d+)$/)))
    if (is("PATCH", /^\/sessions\/\d+$/)) return json(world.updateSession(id(/(\d+)$/), body().note ?? null))
    if (is("DELETE", /^\/sessions\/\d+$/)) return (world.deleteSession(id(/(\d+)$/)), none())
    if (is("POST", /^\/manual-entries$/)) return json(world.addManual(body()))
    if (is("DELETE", /^\/manual-entries\/\d+$/)) return (world.deleteManual(id(/(\d+)$/)), none())

    if (is("GET", /^\/stats$/)) return json(world.stats())
    if (is("GET", /^\/settings$/)) return json(world.settings)
    if (is("PUT", /^\/settings$/)) return json(world.saveSettings(body() as Settings))

    if (is("GET", /^\/sources$/)) return json(world.sources())
    if (is("POST", /^\/import\/apple-health$/)) {
      const file = init?.body instanceof FormData ? init.body.get("file") : null
      if (!(file instanceof File)) return problem(400, "Choose an export.zip or export.xml file.")
      if (!/\.(zip|xml)$/i.test(file.name)) return problem(400, `${file.name} is not an Apple Health export. Choose export.zip, or the export.xml inside it.`)
      await wait(1200)
      return json(world.importAppleHealth(file.name))
    }
    if (is("DELETE", /^\/import\/batches\/\d+$/)) return (world.deleteBatch(id(/(\d+)$/)), none())
    if (is("PUT", /^\/sources\/apple-health\/ingest$/)) return json(world.setIngest(body().enabled))
    if (is("POST", /^\/sources\/apple-health\/ingest\/token$/)) return json(world.renewIngestToken())

    if (is("GET", /^\/trot$/)) return json(world.trotStatus())
    if (is("POST", /^\/import\/trot$/)) {
      await wait(900)
      return json(world.importTrot())
    }

    // A treadmill's odometer, maintenance log and reminders (mock/maintenance.ts).
    if (is("GET", /^\/devices\/\d+\/maintenance$/)) return json(world.care.response(id(/^\/devices\/(\d+)/)))
    if (is("PUT", /^\/devices\/\d+\/odometer$/)) return json(world.care.setOdometer(id(/^\/devices\/(\d+)/), body()))
    if (is("POST", /^\/devices\/\d+\/maintenance\/log$/)) return json(world.care.addEntry(id(/^\/devices\/(\d+)/), body()))
    if (is("PATCH", /^\/devices\/\d+\/maintenance\/log\/\d+$/)) return json(world.care.patchEntry(id(/^\/devices\/(\d+)/), id(/(\d+)$/), body()))
    if (is("DELETE", /^\/devices\/\d+\/maintenance\/log\/\d+$/)) return (world.care.deleteEntry(id(/^\/devices\/(\d+)/), id(/(\d+)$/)), none())

    // A treadmill's profile, photo and manual incline (mock/profile.ts).
    if (is("GET", /^\/devices\/\d+\/profile$/)) return json(world.profiles.profile(id(/^\/devices\/(\d+)/)))
    if (is("PUT", /^\/devices\/\d+\/profile$/)) return json(world.profiles.update(id(/^\/devices\/(\d+)/), body()))
    if (is("PUT", /^\/devices\/\d+\/incline$/)) return json(world.profiles.setIncline(id(/^\/devices\/(\d+)/), body().on))
    if (is("GET", /^\/devices\/\d+\/photo$/)) {
      const photo = await world.profiles.photo(id(/^\/devices\/(\d+)/))
      const etag = `"${photo.info.version}"`
      if (new Headers(init?.headers).get("If-None-Match") === etag) return new Response(null, { status: 304, headers: { ETag: etag } })
      return new Response(photo.blob, { status: 200, headers: { "Content-Type": photo.info.contentType, ETag: etag, "Cache-Control": "private, no-cache" } })
    }
    if (is("PUT", /^\/devices\/\d+\/photo$/)) {
      const sent = init?.body
      const file = sent instanceof FormData ? sent.get("file") : sent instanceof Blob ? sent : sent instanceof ArrayBuffer ? new Blob([sent]) : null
      return json(await world.profiles.putPhoto(id(/^\/devices\/(\d+)/), file instanceof Blob ? file : null))
    }
    if (is("DELETE", /^\/devices\/\d+\/photo$/)) return (world.profiles.deletePhoto(id(/^\/devices\/(\d+)/)), none())

    if (is("POST", /^\/ui\/show-main$/)) return (console.info("[mock] show the main window"), none())
    if (is("POST", /^\/ui\/quit$/)) return (console.info("[mock] quit"), none())

    return problem(404, `No route for ${method} /api${path}.`)
  }

  window.fetch = async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(input instanceof Request ? input.url : String(input), location.href)
    if (url.origin !== location.origin || !url.pathname.startsWith("/api/")) return realFetch(input, init)
    if (dead()) throw new TypeError("Failed to fetch")
    // For scripts and widgets: answered without the access token.
    if (url.pathname === "/api/v1/today") {
      const today = world.todayV1()
      if (url.searchParams.get("format") === "text") return new Response(String(today.steps), { headers: { "Content-Type": "text/plain" } })
      return json(today)
    }
    if (setup.noAccess) return problem(401, "This page was not opened by Tread. Open it from the Tread window or the menu bar.")
    const method = (init?.method ?? "GET").toUpperCase()
    // A little latency, so in-flight states are visible as they would be against the app.
    if (method !== "GET") await wait(220)
    const path = url.pathname.slice("/api".length)
    if (failing?.(method, path)) return problem(500, FAIL_MESSAGE)
    try {
      return await route(method, url.pathname.slice("/api".length), url.searchParams, init)
    } catch (error) {
      if (error instanceof MockProblem || error instanceof CareProblem) return problem(error.status, error.message)
      throw error
    }
  }

  installMockXhr()
  Object.assign(window, { treadMock: { world, scenario: name } })
  console.info(`[mock] scenario "${name}". Others: ?mock=idle|running|paused|disconnected|connect-fails|reconnecting|goal-met|empty|bluetooth-off|unauthorized|unreachable|noaccess|stale|no-switches|no-energy, and ?trot=running|found|imported, ?profile=no-photo|incline-on|generic|motorised|two, ?fail=${Object.keys(FAIL_GROUPS).join("|")}`)
}
