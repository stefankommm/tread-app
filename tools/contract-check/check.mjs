// Checks a running Tread against the page's contract, web/src/lib/api-types.ts.
//
// Every JSON answer is checked against the TypeScript shape the page expects, read from that file with the
// TypeScript compiler (so this check cannot drift from it): missing or extra keys, wrong kinds, enum strings,
// nulls where none are allowed, "YYYY-MM-DD" days and ISO times with an offset. Then the simulator is walked
// through the API (connect, start, two speeds, pause, start again, end) while /api/events is read, and the step
// counts of the state, the day, the hours, the session, its minutes and the stats must agree exactly. The manual
// incline is raised half way through the walk: the session must then be "mixed", with Tread's energy above the pad's.
//
// Run it against the demo, which it changes (a manual entry, an import, a note, a deleted session, a forgotten
// device, a new ingest token, a walk; the virtual pad's profile, photo, odometer and log are changed and put back). Bluetooth off and an empty Trot folder keep it away from the real pad and
// from Trot's real database:
//   dotnet run --project src/Tread.App -- --no-window --demo --access-token dev --Tread:Bluetooth=false --Tread:TrotFolder=/tmp/no-trot
//   node tools/contract-check/check.mjs [--base http://127.0.0.1:5745] [--token dev] [--walk-only]
// It needs `pnpm install` in web/ (for the TypeScript compiler). Exit code 0 when everything holds.
import { createRequire } from "node:module"
import path from "node:path"
import { fileURLToPath } from "node:url"

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../..")
const ts = createRequire(path.join(root, "web/package.json"))("typescript")

const arg = (name, fallback) => {
  const i = process.argv.indexOf(name)
  return i > 0 ? process.argv[i + 1] : fallback
}
const base = arg("--base", "http://127.0.0.1:5745")
const token = arg("--token", "dev")
const walkOnly = process.argv.includes("--walk-only")

// ---- The contract, from api-types.ts --------------------------------------------------------------------------

const file = path.join(root, "web/src/lib/api-types.ts")
const program = ts.createProgram([file], { strict: true, noEmit: true })
const checker = program.getTypeChecker()
const types = new Map()
ts.forEachChild(program.getSourceFile(file), (node) => {
  if (ts.isInterfaceDeclaration(node) || ts.isTypeAliasDeclaration(node))
    types.set(node.name.text, checker.getDeclaredTypeOfSymbol(checker.getSymbolAtLocation(node.name)))
})

// The contract says which strings are days and which are times only in comments; the names say it reliably.
const dayKeys = new Set(["date", "start", "firstDay", "purchaseDate", "firstUse", "since", "dueBy", "endsOn"])
const timeKeys = new Set(["now", "timestamp", "startedAt", "endedAt", "time", "importedAt", "lastConnectedAt", "lastImportAt", "lastSampleAt", "from", "to", "updatedAt"])
const dayPattern = /^\d{4}-\d{2}-\d{2}$/
const timePattern = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$/

function validate(type, value, where, key, out) {
  if (type.isUnion()) {
    const tries = type.types.map((t) => {
      const e = []
      validate(t, value, where, key, e)
      return e
    })
    if (!tries.some((e) => e.length === 0)) {
      const kinds = type.types.map((t) => checker.typeToString(t)).join(" | ")
      out.push(`${where}: ${JSON.stringify(value)?.slice(0, 80)} is not ${kinds}`)
    }
    return
  }
  const f = type.flags
  if (f & ts.TypeFlags.Null) return value === null || out.push(`${where}: expected null`)
  if (f & ts.TypeFlags.Undefined) return value === undefined || out.push(`${where}: expected nothing`)
  if (f & ts.TypeFlags.StringLiteral) return value === type.value || out.push(`${where}: expected "${type.value}"`)
  if (f & (ts.TypeFlags.Boolean | ts.TypeFlags.BooleanLiteral)) return typeof value === "boolean" || out.push(`${where}: expected a boolean`)
  if (f & ts.TypeFlags.Number) {
    if (typeof value !== "number" || !Number.isFinite(value)) out.push(`${where}: expected a number, got ${JSON.stringify(value)}`)
    return
  }
  if (f & ts.TypeFlags.String) {
    if (typeof value !== "string") return out.push(`${where}: expected a string, got ${JSON.stringify(value)}`)
    // "from" and "to" are times everywhere except in TrotStatus.importable, where the contract makes them days.
    const isDay = dayKeys.has(key) || /\.importable\.(from|to)$/.test(where)
    if (isDay && !dayPattern.test(value)) out.push(`${where}: "${value}" is not YYYY-MM-DD`)
    if (!isDay && timeKeys.has(key) && !timePattern.test(value)) out.push(`${where}: "${value}" is not an ISO time with offset`)
    return
  }
  if (checker.isArrayType(type)) {
    if (!Array.isArray(value)) return out.push(`${where}: expected an array`)
    const item = checker.getTypeArguments(type)[0]
    value.forEach((v, i) => validate(item, v, `${where}[${i}]`, key, out))
    return
  }
  if (value === null || typeof value !== "object" || Array.isArray(value))
    return out.push(`${where}: expected ${checker.typeToString(type)}, got ${JSON.stringify(value)?.slice(0, 80)}`)
  const index = checker.getIndexInfosOfType(type)[0]
  const props = checker.getPropertiesOfType(type)
  for (const p of props) {
    const optional = (p.flags & ts.SymbolFlags.Optional) !== 0
    const v = value[p.name]
    if (!(p.name in value)) {
      if (!optional) out.push(`${where}.${p.name}: missing`)
      continue
    }
    validate(checker.getTypeOfSymbol(p), v, `${where}.${p.name}`, p.name, out)
  }
  const known = new Set(props.map((p) => p.name))
  for (const k of Object.keys(value)) {
    if (known.has(k)) continue
    if (index) validate(index.type, value[k], `${where}.${k}`, k, out)
    else out.push(`${where}.${k}: not in the contract`)
  }
}

// ---- HTTP ----------------------------------------------------------------------------------------------------

const results = []
let failures = 0
function report(ok, what, detail = "") {
  if (!ok) failures++
  results.push(`${ok ? "ok  " : "FAIL"} ${what}${detail ? "  " + detail : ""}`)
  console.log(results.at(-1))
}

async function call(method, route, body, init = {}) {
  const headers = { "X-Tread-Access": token, ...(init.headers ?? {}) }
  if (body !== undefined && !(body instanceof FormData)) headers["Content-Type"] = "application/json"
  const r = await fetch(base + route, { method, headers, body: body === undefined ? undefined : body instanceof FormData ? body : JSON.stringify(body) })
  const text = await r.text()
  let json
  try {
    json = text ? JSON.parse(text) : undefined
  } catch {
    json = text
  }
  return { status: r.status, json }
}

/** Calls a route and checks its status and, when a type is named, the JSON against it. */
async function check(method, route, { body, status = 200, type, label } = {}) {
  const r = await call(method, route, body)
  const what = `${method.padEnd(6)} ${label ?? route}`
  if (r.status !== status) {
    report(false, what, `status ${r.status}, expected ${status}: ${JSON.stringify(r.json)?.slice(0, 200)}`)
    return r.json
  }
  if (type) {
    const errors = []
    validate(types.get(type), r.json, type, "", errors)
    report(errors.length === 0, what, errors.length ? errors.slice(0, 6).join("; ") : `-> ${type}`)
  } else report(true, what, `-> ${status}`)
  return r.json
}

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms))
const state = () => call("GET", "/api/state").then((r) => r.json)
async function until(what, test, seconds = 20) {
  for (let i = 0; i < seconds * 4; i++) {
    const s = await state()
    if (test(s)) return s
    await sleep(250)
  }
  throw new Error(`timed out waiting for ${what}`)
}

/** The state once it passes the test, or the last one read after a few seconds: today's totals are read again
 * shortly after a write, not within it. */
async function settled(test, seconds = 5) {
  let s
  for (let i = 0; i < seconds * 4; i++) {
    s = await state()
    if (test(s)) break
    await sleep(250)
  }
  return s
}

/** Reads /api/events in the background: every "state" event, validated. */
function listen() {
  const seen = { events: 0, invalid: [], states: [], stop: () => {} }
  const abort = new AbortController()
  seen.stop = () => abort.abort()
  ;(async () => {
    const r = await fetch(base + "/api/events", { headers: { "X-Tread-Access": token }, signal: abort.signal })
    seen.contentType = r.headers.get("content-type")
    const decoder = new TextDecoder()
    let buffer = ""
    for await (const chunk of r.body) {
      buffer += decoder.decode(chunk, { stream: true })
      let end
      while ((end = buffer.indexOf("\n\n")) >= 0) {
        const block = buffer.slice(0, end)
        buffer = buffer.slice(end + 2)
        const event = /^event: (.*)$/m.exec(block)?.[1]
        const data = block.split("\n").filter((l) => l.startsWith("data:")).map((l) => l.slice(5).trim()).join("\n")
        if (event !== "state") continue
        const value = JSON.parse(data)
        const errors = []
        validate(types.get("AppState"), value, "AppState", "", errors)
        seen.events++
        seen.states.push({ at: Date.now(), value })
        if (errors.length) seen.invalid.push(...errors)
      }
    }
  })().catch((e) => {
    if (e.name !== "AbortError") seen.invalid.push("stream: " + e.message)
  })
  return seen
}

// ---- 1. Every route's shape ----------------------------------------------------------------------------------

const today = (await state())?.today?.date
if (!today) {
  console.error(`No answer from ${base}/api/state with the token "${token}".`)
  process.exit(2)
}
const addDays = (key, n) => {
  const d = new Date(key + "T12:00:00Z")
  d.setUTCDate(d.getUTCDate() + n)
  return d.toISOString().slice(0, 10)
}

if (!walkOnly) {
  console.log(`\n# Shapes (${base}, today ${today})`)
  const unauthorized = await fetch(base + "/api/state")
  report(unauthorized.status === 401, "GET    /api/state without the token", `-> ${unauthorized.status}`)
  await check("GET", "/api/state", { type: "AppState" })
  const events = listen()
  await sleep(1500)
  events.stop()
  report(events.events > 0 && events.invalid.length === 0 && /text\/event-stream/.test(events.contentType ?? ""), "GET    /api/events",
    `${events.events} state events, ${events.contentType}${events.invalid.length ? "; " + events.invalid.slice(0, 3).join("; ") : ""}`)

  const devices = await check("GET", "/api/devices", { type: "DevicesResponse" })
  await check("POST", "/api/devices/scan", { status: 204 })
  await sleep(3000)
  const scanned = await check("GET", "/api/devices", { type: "DevicesResponse", label: "/api/devices (after 3 s of scanning)" })
  // With Bluetooth on the scan is still running; without it, it has ended at once after listing the virtual pad.
  report(scanned.found.length > 0 && (scanned.scanning === true || scanned.found.some((d) => d.driverId === "simulator")), "scan finds devices",
    `${scanned.scanning ? "scanning" : "finished"}: ${scanned.found.map((d) => `${d.name} (${d.driverId})`).join(", ")}`)
  const pad = devices.saved.find((d) => d.driverId !== "simulator") ?? devices.saved[0]
  if (pad) {
    await check("PATCH", `/api/devices/${pad.id}`, { body: { name: "Contract Pad" }, type: "SavedDevice", label: "/api/devices/{id} rename" })
    const back = await check("PATCH", `/api/devices/${pad.id}`, { body: { name: pad.name, autoConnect: pad.autoConnect }, type: "SavedDevice", label: "/api/devices/{id} back" })
    report(back?.name === pad.name, "rename round trip", `"${back?.name}"`)
  }

  const from = addDays(today, -41)
  const range = await check("GET", `/api/days?from=${from}&to=${today}`, { type: "DaysResponse", label: "/api/days?from&to (6 weeks)" })
  report(range.days.length === 42 && range.days[0].date === from && range.days.at(-1).date === today, "days: one per day, both ends included", `${range.days.length} days`)
  const walked = range.days.filter((d) => d.sessions > 0 && d.date !== today).at(-1)
  const detail = await check("GET", `/api/days/${walked.date}`, { type: "DayDetailResponse", label: `/api/days/{date} (${walked.date})` })
  report(detail.hours.length === 24 && detail.hours.reduce((s, h) => s + h.steps, 0) === detail.summary.steps && detail.summary.steps === walked.steps,
    "day: 24 hours that add up to the day, same as /api/days", `${detail.summary.steps} steps`)
  await check("GET", "/api/days/2026-13-45", { status: 400, type: "Problem", label: "/api/days/{bad date}" })

  const session = detail.sessions[0]
  const full = await check("GET", `/api/sessions/${session.id}`, { type: "SessionDetail" })
  report(full.minutes.reduce((s, m) => s + m.steps, 0) === full.steps, "session minutes add up to the session", `${full.steps} steps in ${full.minutes.length} minutes`)
  await check("PATCH", `/api/sessions/${session.id}`, { body: { note: "Checked by contract-check" }, type: "SessionSummary" })
  await check("GET", "/api/sessions/999999", { status: 404, type: "Problem", label: "/api/sessions/{missing}" })

  const before = (await state()).today.steps
  const entry = await check("POST", "/api/manual-entries", { body: { date: today, steps: 1234, note: "contract" }, type: "ManualEntry" })
  const withEntry = (await settled((s) => s.today.steps - before === 1234)).today.steps
  report(withEntry - before === 1234, "manual entry adds to today", `${before} -> ${withEntry}`)
  await check("DELETE", `/api/manual-entries/${entry.id}`, { status: 204 })
  const withoutEntry = (await settled((s) => s.today.steps === before)).today.steps
  report(withoutEntry === before, "deleting it takes it away again", `${withEntry} -> ${withoutEntry}`)
  await check("POST", "/api/manual-entries", { body: { date: today, steps: -5 }, status: 400, type: "Problem", label: "/api/manual-entries (negative)" })

  await check("GET", "/api/stats", { type: "Stats" })
  const settings = await check("GET", "/api/settings", { type: "Settings" })
  const saved = await check("PUT", "/api/settings", { body: { ...settings, dailyStepGoal: 9000 }, type: "Settings" })
  report(saved.dailyStepGoal === 9000 && (await state()).today.goal === 9000, "goal change reaches today's goal")
  await check("PUT", "/api/settings", { body: settings, type: "Settings", label: "/api/settings (back)" })

  await check("GET", "/api/sources", { type: "SourcesResponse" })
  const at = (h, m) => `${addDays(today, -1)} ${String(h).padStart(2, "0")}:${String(m).padStart(2, "0")}:00 +0000`
  const xml = `<?xml version="1.0" encoding="UTF-8"?>\n<HealthData locale="en_US">\n <ExportDate value="${at(23, 0)}"/>\n` +
    ` <Record type="HKQuantityTypeIdentifierStepCount" sourceName="iPhone" unit="count" creationDate="${at(6, 10)}" startDate="${at(6, 0)}" endDate="${at(6, 10)}" value="321"/>\n</HealthData>\n`
  const form = new FormData()
  form.append("file", new Blob([xml], { type: "text/xml" }), "export.xml")
  const batch = await check("POST", "/api/import/apple-health", { body: form, type: "ImportBatch" })
  const notExport = new FormData()
  notExport.append("file", new Blob(["date,steps\n"], { type: "text/csv" }), "steps.csv")
  await check("POST", "/api/import/apple-health", { body: notExport, status: 400, type: "Problem", label: "/api/import/apple-health (not an export)" })
  if (batch?.id) await check("DELETE", `/api/import/batches/${batch.id}`, { status: 204, label: "/api/import/batches/{id}" })

  // Receiving steps from the network: switched for the next start, then back; a new ingest token.
  const sources = (await call("GET", "/api/sources")).json
  const lan = sources.appleHealth.ingest !== null
  const flipped = await check("PUT", "/api/sources/apple-health/ingest", { body: { enabled: !lan }, type: "SourcesResponse", label: "/api/sources/apple-health/ingest (switched)" })
  report(flipped?.appleHealth?.ingestPendingRestart === true, "switching ingest waits for the next start")
  const back = await check("PUT", "/api/sources/apple-health/ingest", { body: { enabled: lan }, type: "SourcesResponse", label: "/api/sources/apple-health/ingest (back)" })
  report(back?.appleHealth?.ingestPendingRestart === false, "switched back: nothing pending")
  await check("PUT", "/api/sources/apple-health/ingest", { body: {}, status: 400, type: "Problem", label: "/api/sources/apple-health/ingest (no enabled)" })
  await check("POST", "/api/sources/apple-health/ingest/token", { type: "SourcesResponse" })

  // The treadmill's own switches (the demo's virtual pad has both), changed and put back.
  const switches = await check("GET", "/api/treadmill/switches", { type: "SwitchesResponse" })
  const beep = switches?.switches?.find((s) => s.id === "beep")
  if (beep?.available) {
    const muted = await check("PUT", "/api/treadmill/switches/beep", { body: { on: !beep.on }, type: "SwitchesResponse", label: "/api/treadmill/switches/beep" })
    report(muted?.switches?.find((s) => s.id === "beep")?.on === !beep.on, "the beep switch changes")
    await check("PUT", "/api/treadmill/switches/beep", { body: { on: beep.on }, type: "SwitchesResponse", label: "/api/treadmill/switches/beep (back)" })
  } else report(false, "the virtual pad's beep switch is available", JSON.stringify(switches))
  await check("PUT", "/api/treadmill/switches/light", { body: { on: true }, status: 404, type: "Problem", label: "/api/treadmill/switches/{unknown}" })

  // Trot: found or not; an import only when there is something to import (nothing of Trot is written to).
  const trot = await check("GET", "/api/trot", { type: "TrotStatus" })
  if (trot?.importable) await check("POST", "/api/import/trot", { type: "ImportBatch" })
  else await check("POST", "/api/import/trot", { status: 404, type: "Problem", label: "/api/import/trot (no Trot here)" })

  // Today for scripts: no token, only on 127.0.0.1.
  const open = await fetch(base + "/api/v1/today")
  const todayV1 = await open.json()
  const v1Errors = []
  validate(types.get("TodayV1"), todayV1, "TodayV1", "", v1Errors)
  report(open.status === 200 && v1Errors.length === 0, "GET    /api/v1/today without the token", v1Errors.slice(0, 6).join("; ") || `-> TodayV1, ${todayV1.steps} steps`)
  const asText = await fetch(base + "/api/v1/today?format=text")
  const stepsText = await asText.text()
  const stateNow = await state()
  report(asText.status === 200 && /^text\/plain/.test(asText.headers.get("content-type") ?? "") && /^\d+$/.test(stepsText),
    "GET    /api/v1/today?format=text", `"${stepsText}" (${asText.headers.get("content-type")})`)
  report(todayV1.date === stateNow.today.date && Math.abs(todayV1.steps - stateNow.today.steps) <= 10, "today for scripts = /api/state today",
    `${todayV1.steps} vs ${stateNow.today.steps} (the virtual pad may be walking)`)
  const openPost = await fetch(base + "/api/v1/today", { method: "POST" })
  report(openPost.status === 401, "POST   /api/v1/today without the token is refused", `-> ${openPost.status}`)

  // A device's profile, photo, incline and maintenance, on the virtual pad; everything is put back.
  const virtualPad = (await call("GET", "/api/devices")).json.saved.find((d) => d.driverId === "simulator")
  if (virtualPad) {
    const id = virtualPad.id
    const profile = await check("GET", `/api/devices/${id}/profile`, { type: "DeviceProfile", label: "/api/devices/{id}/profile" })
    const edited = await check("PUT", `/api/devices/${id}/profile`, {
      body: { productName: "Contract Pad", purchaseDate: today, specs: [{ label: "Délka běžecké plochy", value: "100 cm" }] },
      type: "DeviceProfile", label: "/api/devices/{id}/profile (edit)",
    })
    report(edited?.productName === "Contract Pad" && edited?.sources?.specs === "user" && edited?.specs?.length === 1, "the user's values win, the rest stays",
      `${edited?.productName}, specs from ${edited?.sources?.specs}, lubrication from ${edited?.sources?.lubricationIntervalKm}`)
    const reset = await check("PUT", `/api/devices/${id}/profile`, { body: { productName: null, purchaseDate: null, specs: null }, type: "DeviceProfile", label: "/api/devices/{id}/profile (back)" })
    report(reset?.productName === profile?.productName, "null goes back to the default", `"${reset?.productName}"`)
    await check("PUT", `/api/devices/${id}/profile`, { body: { colour: "grey" }, status: 400, type: "Problem", label: "/api/devices/{id}/profile (unknown field)" })

    // A made-up WebP: the app tells photos by their first bytes and keeps them as sent.
    const webp = new Uint8Array([...new TextEncoder().encode("RIFF"), 0x24, 0, 0, 0, ...new TextEncoder().encode("WEBPVP8 "), ...new Array(32).fill(7)])
    const put = await fetch(`${base}/api/devices/${id}/photo`, { method: "PUT", headers: { "X-Tread-Access": token, "Content-Type": "image/webp" }, body: webp })
    const photo = await put.json()
    const photoErrors = []
    validate(types.get("DevicePhoto"), photo, "DevicePhoto", "", photoErrors)
    report(put.status === 200 && photoErrors.length === 0, "PUT    /api/devices/{id}/photo (raw)", photoErrors.join("; ") || `-> DevicePhoto ${photo.contentType}, ${photo.bytes} bytes`)
    const got = await fetch(`${base}/api/devices/${id}/photo`, { headers: { "X-Tread-Access": token } })
    const bytes = new Uint8Array(await got.arrayBuffer())
    report(got.status === 200 && got.headers.get("content-type") === "image/webp" && bytes.length === webp.length && bytes.every((b, i) => b === webp[i])
      && got.headers.get("etag") === `"${photo.version}"` && /no-cache/.test(got.headers.get("cache-control") ?? ""),
      "GET    /api/devices/{id}/photo", `${got.status}, ${got.headers.get("content-type")}, ${bytes.length} bytes, ETag ${got.headers.get("etag")}, ${got.headers.get("cache-control")}`)
    const again = await fetch(`${base}/api/devices/${id}/photo`, { headers: { "X-Tread-Access": token, "If-None-Match": got.headers.get("etag") } })
    report(again.status === 304, "GET    /api/devices/{id}/photo with If-None-Match", `-> ${again.status}`)
    const stranger = await fetch(`${base}/api/devices/${id}/photo`)
    report(stranger.status === 401, "GET    /api/devices/{id}/photo without the token", `-> ${stranger.status}`)
    const form = new FormData()
    form.append("file", new Blob([webp], { type: "image/webp" }), "pad.webp")
    await check("PUT", `/api/devices/${id}/photo`, { body: form, type: "DevicePhoto", label: "/api/devices/{id}/photo (multipart)" })
    const summary = (await call("GET", "/api/devices")).json.saved.find((d) => d.id === id)?.profile
    report(summary?.hasPhoto === true && typeof summary?.photoVersion === "string", "the device list says it has a photo", JSON.stringify(summary))
    const notPhoto = await fetch(`${base}/api/devices/${id}/photo`, { method: "PUT", headers: { "X-Tread-Access": token, "Content-Type": "image/png" }, body: "<svg/>" })
    report(notPhoto.status === 400, "PUT    /api/devices/{id}/photo (not an image) is refused", `-> ${notPhoto.status}`)
    await check("DELETE", `/api/devices/${id}/photo`, { status: 204, label: "/api/devices/{id}/photo" })
    await check("GET", `/api/devices/${id}/photo`, { status: 404, type: "Problem", label: "/api/devices/{id}/photo (removed)" })

    await check("PUT", `/api/devices/${id}/incline`, { body: { on: true }, status: 409, type: "Problem", label: "/api/devices/{id}/incline (no manual incline)" })
    await check("PUT", `/api/devices/${id}/profile`, { body: { inclineAdjustment: "manual", maxInclinePercent: 3 }, type: "DeviceProfile", label: "/api/devices/{id}/profile (manual 3 %)" })
    const raised = await check("PUT", `/api/devices/${id}/incline`, { body: { on: true }, type: "InclineInfo", label: "/api/devices/{id}/incline (on)" })
    report(raised?.on === true && raised?.appliedPercent === 3, "the incline is raised", JSON.stringify(raised))
    const shown = await settled((st) => st.connection.device?.profile.incline.on === true)
    if (shown.connection.device?.id === id) report(shown.connection.device.profile.incline.appliedPercent === 3, "the state shows it", JSON.stringify(shown.connection.device.profile.incline))
    await check("PUT", `/api/devices/${id}/incline`, { body: { on: false }, type: "InclineInfo", label: "/api/devices/{id}/incline (off)" })
    await check("PUT", `/api/devices/${id}/profile`, { body: { inclineAdjustment: null, maxInclinePercent: null }, type: "DeviceProfile", label: "/api/devices/{id}/profile (incline back)" })

    const maintenance = await check("GET", `/api/devices/${id}/maintenance`, { type: "MaintenanceResponse", label: "/api/devices/{id}/maintenance" })
    const baseline = maintenance?.odometer?.beforeTread
    const withBefore = await check("PUT", `/api/devices/${id}/odometer`, { body: { beltHours: 10, km: 25 }, type: "MaintenanceResponse", label: "/api/devices/{id}/odometer" })
    report(Math.abs(withBefore?.odometer?.km - maintenance?.odometer?.recorded?.km - 25) < 1e-6, "the odometer adds the km before Tread", `${maintenance?.odometer?.km} -> ${withBefore?.odometer?.km}`)
    const entry = await check("POST", `/api/devices/${id}/maintenance/log`, { body: { kind: "lubrication", amountMl: 8, note: "contract" }, type: "MaintenanceEntry", label: "/api/devices/{id}/maintenance/log" })
    const lubricated = (await call("GET", `/api/devices/${id}/maintenance`)).json
    report(lubricated?.lubrication?.neverLogged === false && lubricated?.lubrication?.since === today, "a lubrication starts the count again", JSON.stringify(lubricated?.lubrication)?.slice(0, 160))
    await check("PATCH", `/api/devices/${id}/maintenance/log/${entry?.id}`, { body: { date: addDays(today, -3) }, type: "MaintenanceEntry", label: "/api/devices/{id}/maintenance/log/{entryId} (back-dated)" })
    await check("POST", `/api/devices/${id}/maintenance/log`, { body: { kind: "oil" }, status: 400, type: "Problem", label: "/api/devices/{id}/maintenance/log (unknown kind)" })
    await check("DELETE", `/api/devices/${id}/maintenance/log/${entry?.id}`, { status: 204, label: "/api/devices/{id}/maintenance/log/{entryId}" })
    await check("PUT", `/api/devices/${id}/odometer`, { body: { beltHours: baseline?.beltHours || null, km: baseline?.km || null }, type: "MaintenanceResponse", label: "/api/devices/{id}/odometer (back)" })
    const st = await state()
    if (st.connection.device?.id === id) report(st.maintenance?.deviceId === id, "the state carries the connected pad's reminders", JSON.stringify(st.maintenance))
    report(typeof st.beltRun?.advisoryMinutes === "number", "the state carries the belt run", JSON.stringify(st.beltRun))
  } else report(false, "the virtual pad is saved", "no simulator device to check the profile routes on")

  await check("POST", "/api/ui/show-main", { status: 204 })
  await check("PUT", "/api/treadmill/speed", { body: { kmh: "fast" }, status: 400, type: "Problem", label: "/api/treadmill/speed (not a number)" })
  await check("DELETE", `/api/sessions/${session.id}`, { status: 204 })
  await check("GET", `/api/sessions/${session.id}`, { status: 404, type: "Problem", label: "/api/sessions/{deleted}" })
  const demoPad = devices.saved.find((d) => d.driverId === "demo")
  if (demoPad) {
    await check("DELETE", `/api/devices/${demoPad.id}`, { status: 204, label: "/api/devices/{id} (the demo's old pad)" })
    const left = await call("GET", "/api/devices")
    report(!left.json.saved.some((d) => d.id === demoPad.id), "forgotten device is gone from the list")
  }
  // /api/ui/quit is left out: it would end the app being checked (headless, it does nothing, see the host's notes).
}

// ---- 2. A walk on the simulator ------------------------------------------------------------------------------

console.log("\n# Walk on the simulator")
const devices = (await call("GET", "/api/devices")).json
const simulator = devices.saved.find((d) => d.driverId === "simulator")
await check("POST", "/api/treadmill/disconnect", { status: 204 })
await until("disconnected", (s) => s.connection.phase === "disconnected")
await check("POST", "/api/treadmill/connect", { body: simulator ? { deviceId: simulator.id } : { candidate: { driverId: "simulator", deviceId: "virtual-pad" } }, status: 204 })
const connected = await until("connected", (s) => s.connection.phase === "connected" && s.telemetry)
const padId = connected.connection.device.id
await call("PUT", `/api/devices/${padId}/profile`, { inclineAdjustment: "manual", maxInclinePercent: 3 })

const statsBefore = (await call("GET", "/api/stats")).json
const before = await state()
const events = listen()

await check("POST", "/api/treadmill/start", { status: 204 })
const counting = await until("countdown or running", (s) => ["starting", "running"].includes(s.telemetry?.state))
await until("running", (s) => s.telemetry?.state === "running", 15)
const applied = (await call("PUT", "/api/treadmill/speed", { kmh: 3.04 })).json
report(applied?.kmh === 3, "speed 3.04 is applied as 3.0 (the pad's 0.1 step)", JSON.stringify(applied))
await until("3.0 km/h", (s) => Math.abs(s.telemetry.speedKmh - 3) < 0.05)
await sleep(12000)
// The fold-out feet go down half way through: what follows is recorded at 3 %.
const inclineOn = await call("PUT", `/api/devices/${padId}/incline`, { on: true })
report(inclineOn.status === 200 && inclineOn.json?.appliedPercent === 3, "PUT    /api/devices/{id}/incline mid-walk", JSON.stringify(inclineOn.json))
const fast = await call("PUT", "/api/treadmill/speed", { kmh: 4.5 })
report(fast.json?.kmh === 4.5, "PUT    /api/treadmill/speed 4.5", JSON.stringify(fast.json))
const atSteep = await until("4.5 km/h", (s) => Math.abs(s.telemetry.speedKmh - 4.5) < 0.05)
await sleep(12000)
// The live walk's totals over these 12 s at 4.5 km/h and 3 %: Tread's energy against the pad's, with no minute or
// clock boundary in the way (the minutes' own figures depend on where the clock's minutes fall).
const steepEnd = await state()
await check("POST", "/api/treadmill/pause", { status: 204 })
const paused = await until("paused", (s) => s.telemetry?.state === "paused")
await sleep(3000)
const stillPaused = await state()
report(stillPaused.session.steps === paused.session.steps && stillPaused.today.steps === paused.today.steps, "no steps while paused", `${paused.session.steps} -> ${stillPaused.session.steps}`)
await check("POST", "/api/treadmill/start", { status: 204, label: "/api/treadmill/start (again)" })
await until("running again", (s) => s.telemetry?.state === "running", 15)
await sleep(8000)
const last = await state()
const sessionId = last.session.id
await check("POST", "/api/treadmill/end", { status: 204 })
const ended = await until("session ended", (s) => s.session === null && s.telemetry?.state !== "running", 20)
await sleep(1500)
events.stop()
await call("PUT", `/api/devices/${padId}/incline`, { on: false })
await call("PUT", `/api/devices/${padId}/profile`, { inclineAdjustment: null, maxInclinePercent: null })

const after = await state()
const session = (await call("GET", `/api/sessions/${sessionId}`)).json
const errors = []
validate(types.get("SessionDetail"), session, "SessionDetail", "", errors)
report(errors.length === 0 && session.live === false, "the walk's SessionDetail", errors.join("; ") || `${session.steps} steps, ${session.activeSeconds} s, ${session.minutes.length} minutes`)
const day = (await call("GET", `/api/days/${today}`)).json
const days = (await call("GET", `/api/days?from=${today}&to=${today}`)).json.days[0]
const statsAfter = (await call("GET", "/api/stats")).json
const sum = (xs, f) => xs.reduce((s, x) => s + f(x), 0)
const treadmill = (d) => d.bySource.treadmill?.steps ?? 0

const agree = [
  ["today rises by the session's steps", after.today.steps - before.today.steps, session.steps],
  ["today's treadmill source rises by the session's steps", treadmill(after.today) - treadmill(before.today), session.steps],
  ["the session's minutes add up to it", sum(session.minutes, (m) => m.steps), session.steps],
  ["/api/days/{today} summary = /api/state today", day.summary.steps, after.today.steps],
  ["/api/days?from=today&to=today = /api/state today", days.steps, after.today.steps],
  ["the 24 hours add up to the day", sum(day.hours, (h) => h.steps), day.summary.steps],
  ["the hours' treadmill steps = the day's treadmill steps", sum(day.hours, (h) => h.bySource.treadmill ?? 0), treadmill(day.summary)],
  ["the day lists the walk with the same steps", day.sessions.find((s) => s.id === sessionId)?.steps, session.steps],
  ["stats lifetime steps rise by the session's steps", statsAfter.lifetime.steps - statsBefore.lifetime.steps, session.steps],
  ["stats lifetime sessions rise by one", statsAfter.lifetime.sessions - statsBefore.lifetime.sessions, 1],
  ["the day counts one more session", after.today.sessions - before.today.sessions, 1],
  ["max speed 4.5", session.maxSpeedKmh, 4.5],
]
for (const [what, got, want] of agree) report(got === want, what, `${got} vs ${want}`)
const close = (a, b) => Math.abs(a - b) < 1e-6
report(session.inclineMixed === true && session.inclinePercent > 0 && session.inclinePercent < 3, "the walk's incline is mixed, its average between 0 and 3 %",
  `${session.inclinePercent} %, mixed ${session.inclineMixed}`)
report(session.energyKcal > session.deviceEnergyKcal && close(sum(session.minutes, (m) => m.energyKcal), session.energyKcal)
  && close(sum(session.minutes, (m) => m.deviceEnergyKcal), session.deviceEnergyKcal), "Tread's energy is above the pad's, minutes add up to both",
  `${session.energyKcal.toFixed(3)} vs the pad's ${session.deviceEnergyKcal.toFixed(3)} kcal`)
// At 4.5 km/h and 3 % the walking equation gives (3.5 + 7.5 + 1.8 * 75 * 0.03) / (3.5 + 7.5) = 1.368.
const steepTread = steepEnd.session.energyKcal - atSteep.session.energyKcal
const steepPad = steepEnd.session.deviceEnergyKcal - atSteep.session.deviceEnergyKcal
report(steepPad > 0 && steepTread / steepPad > 1.3 && steepTread / steepPad < 1.45,
  "12 s at 3 % and 4.5 km/h carry the walking equation's ratio (1.368)", `${steepTread.toFixed(4)} vs the pad's ${steepPad.toFixed(4)} kcal: ${(steepTread / steepPad).toFixed(3)}`)
// Every stored minute is between the flat and the steepest ratio: 1 where it was flat, up to 1.4 at 3 % and 4.5 km/h.
const minuteRatios = session.minutes.filter((m) => m.deviceEnergyKcal > 0).map((m) => ({ m, r: m.energyKcal / m.deviceEnergyKcal }))
report(minuteRatios.length > 0 && minuteRatios.every(({ m, r }) => (m.inclinePercent === 0 ? Math.abs(r - 1) < 1e-9 : r > 1 && r < 1.45)),
  "each minute's ratio fits its incline (1 flat, above 1 and below 1.45 with incline)", minuteRatios.map(({ m, r }) => `${m.inclinePercent.toFixed(2)} %: ${r.toFixed(3)}`).join(", "))
const walking = last.session.activeSeconds
report(Math.abs(session.activeSeconds - walking) <= 3 && session.activeSeconds >= 30, "active seconds leave out the pause", `${session.activeSeconds} s (live showed ${walking} s just before the end)`)

const seconds = (events.states.at(-1).at - events.states[0].at) / 1000
const stepsSeen = events.states.map((e) => e.value.today.steps)
const rising = stepsSeen.every((v, i) => i === 0 || v >= stepsSeen[i - 1])
report(events.invalid.length === 0 && events.events > seconds * 0.8 && rising, "/api/events during the walk",
  `${events.events} valid state events in ${seconds.toFixed(0)} s, today's steps never went down${events.invalid.length ? "; " + events.invalid.slice(0, 3).join("; ") : ""}`)
const countdowns = new Set(events.states.map((e) => e.value.telemetry?.countdownSeconds).filter((c) => c != null))
report(countdowns.size > 0 || counting.telemetry.state === "running", "countdown seen in the events", [...countdowns].join(", "))
console.log(`\nwalk: session ${sessionId}, ${session.steps} steps, ${session.distanceKm.toFixed(3)} km, ${session.activeSeconds} s; today ${before.today.steps} -> ${after.today.steps}; belt now ${ended.telemetry?.state}`)

console.log(`\n${failures === 0 ? "CONTRACT CHECK PASSED" : `CONTRACT CHECK FAILED: ${failures} failure(s)`} (${results.length} checks)`)
process.exit(failures === 0 ? 0 : 1)
