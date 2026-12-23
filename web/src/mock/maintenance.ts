/**
 * The mock's care of a treadmill: the odometer (the walks recorded on it plus the amounts entered for the time before
 * Tread), the maintenance log, the lubrication and warranty reminders, and the belt run with its break advice. The
 * rules are the backend's (src/Tread.Activity/Maintenance.cs and BeltRun.cs): due at the interval's km or 3 months,
 * whichever first, "soon" in the last tenth before, "overdue" a tenth past; the warranty's reminder from month 21 of
 * 24; a pause of 10 minutes or more ends a belt run.
 *
 * Address options (README.md lists them), with any scenario:
 *   &care=ok|soon|due|overdue|never|new   where the lubrication stands; "new" is a treadmill with no care data at all
 *   &warranty=running|soon|ended|none     the purchase date: 10 months ago, in the last 3 months, over, not given
 *   &beltrun=<minutes>                    the belt has already run this long without a break
 *   &advisory=<minutes>                   Settings.sessionAdvisoryMinutes at the start (0 is off)
 */
import type { DeviceProfile, MaintenanceEntry, MaintenanceEntryInput, MaintenanceKind, MaintenanceResponse, MaintenanceSummary, LubricationState, BeltRun, Settings } from "@/lib/api-types"
import { addDaysToKey, dayKey, isDayKey, parseDayKey } from "@/lib/dates"

import { toIso } from "./history"

/** A refusal with a status, answered as a Problem (the World's MockProblem has the same shape). */
export class CareProblem extends Error {
  readonly status: number
  constructor(status: number, message: string) {
    super(message)
    this.status = status
  }
}

export type CareScenario = "ok" | "soon" | "due" | "overdue" | "never" | "new"
export type WarrantyScenario = "running" | "soon" | "ended" | "none"

const CARE: readonly CareScenario[] = ["ok", "soon", "due", "overdue", "never", "new"]
const WARRANTY: readonly WarrantyScenario[] = ["running", "soon", "ended", "none"]

function query() {
  return new URLSearchParams(location.search)
}

export function careFromAddress(): { care: CareScenario; warranty: WarrantyScenario } {
  const q = query()
  const care = q.get("care") as CareScenario
  const warranty = q.get("warranty") as WarrantyScenario
  return { care: CARE.includes(care) ? care : "ok", warranty: WARRANTY.includes(warranty) ? warranty : "running" }
}

/** ?advisory=30 (or 0, off) starts the mock with that break advice. */
export function advisoryFromAddress(settings: Settings): Settings {
  const asked = query().get("advisory")
  const minutes = asked === null ? NaN : Number(asked)
  return Number.isInteger(minutes) && minutes >= 0 && minutes <= 600 ? { ...settings, sessionAdvisoryMinutes: minutes } : settings
}

/** ?odometer=123456: km entered for before Tread (and belt hours at 4 km/h), for long numbers on the Care card. */
export function odometerFromAddress(): { km: number; beltHours: number } | null {
  const km = Number(query().get("odometer"))
  return km > 0 && km <= 1_000_000 ? { km, beltHours: Math.min(100_000, Math.round((km / 4) * 10) / 10) } : null
}

/** ?beltrun=65: minutes the belt has already run without a break when the page opens; null when not asked. */
export function beltRunFromAddress(): number | null {
  const minutes = Number(query().get("beltrun"))
  return minutes > 0 ? minutes : null
}

const KINDS: readonly MaintenanceKind[] = ["lubrication", "belt-adjust", "cleaning", "note"]
const MONTHS_BETWEEN_LUBRICATIONS = 3
const WARRANTY_REMINDER_MONTHS = 3
const MARGIN = 0.1
const ADVICE = "5-10 ml of lubricant at the centre of the deck, under the belt; too much makes the belt slip."

/** One walk as the odometer sees it. */
export interface CareWalk {
  date: string
  km: number
  beltHours: number
  walkingHours: number
}

interface DeviceCare {
  beforeTread: { beltHours: number; km: number }
  log: MaintenanceEntry[]
  purchaseDate: string | null
  warrantyMonths: number
  intervalKm: number
  advice: string | null
  /** Only walks from this day on count ("new": a treadmill Tread has just met). Null counts every walk. */
  recordFrom: string | null
  /** The day Tread first saw it. */
  seenOn: string
}

/** "YYYY-MM-DD" plus whole months, the last day of a shorter month when the day does not exist (DateOnly.AddMonths). */
export function addMonthsToKey(key: string, months: number): string {
  const d = parseDayKey(key)
  const day = d.getDate()
  d.setDate(1)
  d.setMonth(d.getMonth() + months)
  const last = new Date(d.getFullYear(), d.getMonth() + 1, 0).getDate()
  d.setDate(Math.min(day, last))
  return dayKey(d)
}

/** Whole days from a to b (b later is positive). */
function daysBetween(a: string, b: string): number {
  return Math.round((parseDayKey(b).getTime() - parseDayKey(a).getTime()) / 86_400_000)
}

const r2 = (v: number) => Math.round(v * 100) / 100

function judge(used: number): LubricationState {
  return used >= 1 + MARGIN ? "overdue" : used >= 1 ? "due" : used >= 1 - MARGIN ? "soon" : "ok"
}
const RANK: Record<LubricationState, number> = { ok: 0, soon: 1, due: 2, overdue: 3 }

type ProfileFacts = Pick<DeviceProfile, "purchaseDate" | "warrantyMonths" | "lubricationIntervalKm" | "lubricationAdvice">

export class MockCare {
  private devices = new Map<number, DeviceCare>()
  private nextId = 1

  /** `walks(deviceId)`: the walks Tread recorded on it (the one under way included); imported Trot walks are not. */
  /**
   * `profileOf(deviceId)`: the device's profile, when the profile mock knows it. The purchase date, the warranty, the
   * interval and the advice are then its (as the backend reads them from the profile); else this mock's own.
   * `savePurchase` writes the scenario's purchase date into that profile at the start. Only the first device gets the
   * scenario; any other starts with nothing known.
   */
  private readonly walks: (deviceId: number) => CareWalk[]
  private readonly profileOf: (deviceId: number) => ProfileFacts | null

  constructor(
    deviceIds: number[],
    walks: (deviceId: number) => CareWalk[],
    profileOf: (deviceId: number) => ProfileFacts | null = () => null,
    savePurchase?: (deviceId: number, purchaseDate: string | null) => void,
  ) {
    this.walks = walks
    this.profileOf = profileOf
    const { care, warranty } = careFromAddress()
    const today = dayKey(new Date())
    deviceIds.forEach((id, i) => {
      const seeded = this.seed(id, i === 0 ? care : "new", warranty, today)
      if (i > 0) seeded.recordFrom = null
      this.devices.set(id, seeded)
      if (savePurchase) savePurchase(id, seeded.purchaseDate)
    })
  }

  /** The profile's part: the profile mock's when it knows the device, else this mock's own. */
  private facts(deviceId: number) {
    const d = this.device(deviceId)
    let p: ProfileFacts | null = null
    try {
      p = this.profileOf(deviceId)
    } catch {
      p = null
    }
    return p
      ? { purchaseDate: p.purchaseDate, warrantyMonths: p.warrantyMonths, intervalKm: p.lubricationIntervalKm, advice: p.lubricationAdvice }
      : { purchaseDate: d.purchaseDate, warrantyMonths: d.warrantyMonths, intervalKm: d.intervalKm, advice: d.advice }
  }

  private seed(id: number, care: CareScenario, warranty: WarrantyScenario, today: string): DeviceCare {
    if (care === "new") {
      // A treadmill with nothing known: no walks yet, nothing entered, no purchase date, a driver with no advice.
      return { beforeTread: { beltHours: 0, km: 0 }, log: [], purchaseDate: null, warrantyMonths: 24, intervalKm: 200, advice: null, recordFrom: today, seenOn: today }
    }
    const purchaseDate =
      warranty === "none" ? null : warranty === "soon" ? addMonthsToKey(today, -23) : warranty === "ended" ? addMonthsToKey(today, -25) : addMonthsToKey(today, -10)
    const device: DeviceCare = {
      beforeTread: odometerFromAddress() ?? { beltHours: 19.5, km: 64.3 },
      log: [],
      purchaseDate,
      warrantyMonths: 24,
      intervalKm: 200,
      advice: ADVICE,
      recordFrom: null,
      seenOn: addDaysToKey(today, -120),
    }
    this.devices.set(id, device)
    const km = this.odometerAt(id, today).km
    const entry = (kind: MaintenanceKind, date: string, more: Partial<MaintenanceEntry> = {}) => {
      const at = this.odometerAt(id, date)
      device.log.push({ id: this.nextId++, deviceId: id, kind, date, atKm: r2(at.km), atBeltHours: r2(at.beltHours), amountMl: null, note: null, ...more })
    }
    entry("lubrication", addDaysToKey(today, -125), { amountMl: 10, note: "First time, as the manual says" })
    entry("cleaning", addDaysToKey(today, -50), { note: "Vacuumed under the belt" })
    if (care === "ok") entry("lubrication", addDaysToKey(today, -34), { amountMl: 8 })
    // The last one placed so the reminder lands where the scenario asks: by km for soon and overdue, by time for due.
    if (care === "soon") entry("lubrication", addDaysToKey(today, -52), { amountMl: 8, atKm: r2(km - 186) })
    if (care === "due") entry("lubrication", addDaysToKey(addMonthsToKey(today, -3), -2), { amountMl: 8, atKm: r2(km - 150) })
    if (care === "overdue") entry("lubrication", addDaysToKey(today, -70), { amountMl: 8, atKm: r2(km - 236) })
    if (care === "never") device.log = device.log.filter((e) => e.kind !== "lubrication")
    device.log.sort(latestFirst)
    return device
  }

  has(deviceId: number) {
    return this.devices.has(deviceId)
  }

  /** A treadmill met for the first time (a scan found it). */
  adopt(deviceId: number) {
    if (this.devices.has(deviceId)) return
    const today = dayKey(new Date())
    this.devices.set(deviceId, { beforeTread: { beltHours: 0, km: 0 }, log: [], purchaseDate: null, warrantyMonths: 24, intervalKm: 200, advice: null, recordFrom: null, seenOn: today })
  }

  private device(deviceId: number): DeviceCare {
    const d = this.devices.get(deviceId)
    if (!d) throw new CareProblem(404, "There is no such treadmill.")
    return d
  }

  private recorded(deviceId: number, upTo?: string) {
    const d = this.device(deviceId)
    let km = 0
    let beltHours = 0
    let walkingHours = 0
    let first: string | null = null
    for (const w of this.walks(deviceId)) {
      if (d.recordFrom && w.date < d.recordFrom) continue
      if (!first || w.date < first) first = w.date
      if (upTo && w.date > upTo) continue
      km += w.km
      beltHours += w.beltHours
      walkingHours += w.walkingHours
    }
    return { km, beltHours, walkingHours, first }
  }

  /** The odometer at the end of a day: the entered amounts plus what was recorded up to it. */
  private odometerAt(deviceId: number, day: string) {
    const d = this.device(deviceId)
    const r = this.recorded(deviceId, day)
    return { km: d.beforeTread.km + r.km, beltHours: d.beforeTread.beltHours + r.beltHours }
  }

  response(deviceId: number, today = dayKey(new Date())): MaintenanceResponse {
    const d = this.device(deviceId)
    const f = this.facts(deviceId)
    const r = this.recorded(deviceId)
    const firstUse = f.purchaseDate ?? r.first ?? d.seenOn
    const odometer = {
      beltHours: r2(r.beltHours + d.beforeTread.beltHours),
      walkingHours: r2(r.walkingHours + d.beforeTread.beltHours),
      km: r2(r.km + d.beforeTread.km),
      recorded: { beltHours: r2(r.beltHours), walkingHours: r2(r.walkingHours), km: r2(r.km) },
      beforeTread: { ...d.beforeTread },
      firstUse,
    }

    const last = d.log.filter((e) => e.kind === "lubrication").sort((a, b) => (a.date === b.date ? a.atKm - b.atKm : a.date < b.date ? -1 : 1)).at(-1)
    const since = last?.date ?? firstUse
    const kmSince = Math.max(0, odometer.km - (last?.atKm ?? 0))
    const hoursSince = Math.max(0, odometer.beltHours - (last?.atBeltHours ?? 0))
    const dueBy = addMonthsToKey(since, MONTHS_BETWEEN_LUBRICATIONS)
    const period = daysBetween(since, dueBy)
    const daysLeft = daysBetween(today, dueBy)
    const byKm = judge(kmSince / f.intervalKm)
    const byTime = judge((period - daysLeft) / period)

    let warranty: MaintenanceResponse["warranty"] = null
    if (f.purchaseDate) {
      const endsOn = addMonthsToKey(f.purchaseDate, f.warrantyMonths)
      const from = addMonthsToKey(f.purchaseDate, Math.max(0, f.warrantyMonths - WARRANTY_REMINDER_MONTHS))
      warranty = { purchaseDate: f.purchaseDate, months: f.warrantyMonths, endsOn, reminder: today >= from && today < endsOn, expired: today >= endsOn, daysLeft: daysBetween(today, endsOn) }
    }

    return {
      deviceId,
      odometer,
      lubrication: {
        state: RANK[byKm] > RANK[byTime] ? byKm : byTime,
        neverLogged: !last,
        since,
        kmSince: r2(kmSince),
        beltHoursSince: r2(hoursSince),
        intervalKm: f.intervalKm,
        kmUntilDue: r2(f.intervalKm - kmSince),
        dueBy,
        daysUntilDue: daysLeft,
        advice: f.advice,
      },
      warranty,
      log: [...d.log].sort(latestFirst),
    }
  }

  summary(deviceId: number): MaintenanceSummary | null {
    if (!this.devices.has(deviceId)) return null
    const m = this.response(deviceId)
    const l = m.lubrication
    return { deviceId, lubrication: { state: l.state, kmUntilDue: l.kmUntilDue, daysUntilDue: l.daysUntilDue, neverLogged: l.neverLogged }, warrantyReminder: !!m.warranty?.reminder }
  }

  setOdometer(deviceId: number, body: { beltHours?: unknown; km?: unknown }): MaintenanceResponse {
    const d = this.device(deviceId)
    const hours = body.beltHours ?? null
    const km = body.km ?? null
    if (hours !== null && !(typeof hours === "number" && hours >= 0 && hours <= 100_000)) throw new CareProblem(400, "The hours must be between 0 and 100000.")
    if (km !== null && !(typeof km === "number" && km >= 0 && km <= 1_000_000)) throw new CareProblem(400, "The km must be between 0 and 1000000.")
    d.beforeTread = { beltHours: hours ?? 0, km: km ?? 0 }
    return this.response(deviceId)
  }

  addEntry(deviceId: number, body: Record<string, unknown>): MaintenanceEntry {
    const d = this.device(deviceId)
    const input = read(body, { kind: "" as MaintenanceKind, date: dayKey(new Date()), atKm: null, atBeltHours: null, amountMl: null, note: null }, true)
    const entry = this.place(deviceId, this.nextId++, input)
    d.log.push(entry)
    return entry
  }

  patchEntry(deviceId: number, entryId: number, body: Record<string, unknown>): MaintenanceEntry {
    const d = this.device(deviceId)
    const at = d.log.findIndex((e) => e.id === entryId)
    if (at < 0) throw new CareProblem(404, "There is no such entry.")
    const was = d.log[at]
    // A new date without atKm / atBeltHours takes the odometer of that day.
    const redated = "date" in body
    const input = read(body, { kind: was.kind, date: was.date, atKm: redated ? null : was.atKm, atBeltHours: redated ? null : was.atBeltHours, amountMl: was.amountMl, note: was.note }, false)
    const entry = this.place(deviceId, entryId, input)
    d.log[at] = entry
    return entry
  }

  deleteEntry(deviceId: number, entryId: number) {
    const d = this.device(deviceId)
    if (!d.log.some((e) => e.id === entryId)) throw new CareProblem(404, "There is no such entry.")
    d.log = d.log.filter((e) => e.id !== entryId)
  }

  private place(deviceId: number, id: number, input: Required<MaintenanceEntryInput>): MaintenanceEntry {
    const at = this.odometerAt(deviceId, input.date)
    return {
      id,
      deviceId,
      kind: input.kind,
      date: input.date,
      atKm: r2(input.atKm ?? at.km),
      atBeltHours: r2(input.atBeltHours ?? at.beltHours),
      amountMl: input.amountMl,
      note: input.note && input.note.trim() ? input.note.trim() : null,
    }
  }
}

function latestFirst(a: MaintenanceEntry, b: MaintenanceEntry) {
  return a.date === b.date ? b.atKm - a.atKm : a.date < b.date ? 1 : -1
}

/** The fields of a body over what was there, with the backend's checks and words. */
function read(body: Record<string, unknown>, input: Required<MaintenanceEntryInput>, requireKind: boolean): Required<MaintenanceEntryInput> {
  const out = { ...input }
  const number = (value: unknown, max: number, message: string) => {
    if (value === null) return null
    if (typeof value !== "number" || !(value >= 0 && value <= max)) throw new CareProblem(400, message)
    return value
  }
  for (const [key, value] of Object.entries(body)) {
    if (key === "kind") {
      if (!KINDS.includes(value as MaintenanceKind)) throw new CareProblem(400, 'kind must be "lubrication", "belt-adjust", "cleaning" or "note".')
      out.kind = value as MaintenanceKind
    } else if (key === "date") {
      if (!isDayKey(value)) throw new CareProblem(400, "Give the date as YYYY-MM-DD.")
      out.date = value
    } else if (key === "atKm") out.atKm = number(value, 1_000_000, "atKm must be a number of km between 0 and 1000000, or null.")
    else if (key === "atBeltHours") out.atBeltHours = number(value, 100_000, "atBeltHours must be a number of hours between 0 and 100000, or null.")
    else if (key === "amountMl") out.amountMl = number(value, 1000, "amountMl must be a number of ml between 0 and 1000, or null.")
    else if (key === "note") {
      if (value !== null && typeof value !== "string") throw new CareProblem(400, "note must be text or null.")
      if (typeof value === "string" && value.length > 1000) throw new CareProblem(400, "The note can be at most 1000 characters.")
      out.note = value
    }
  }
  if (requireKind && !out.kind) throw new CareProblem(400, 'kind must be "lubrication", "belt-adjust", "cleaning" or "note".')
  return out
}

// ---- the belt run ----------------------------------------------------------------------------------------------

const BREAK_RESETS_MS = 10 * 60_000
const READING_GAP_MS = 10_000

/** The belt's continuous running time from the once-a-second readings, as the backend's BeltRun adds it up. */
export class MockBeltRun {
  private seconds = 0
  private startedAt: number | null = null
  private lastMovingAt: number | null = null
  private lastAt: number | null = null
  private lastMoving = false

  /** A run already going when the page opened: `minutes` long, moving now or stopped `stoppedAgoS` seconds ago. */
  seed(minutes: number, moving: boolean, stoppedAgoS = 60) {
    const now = Date.now()
    this.seconds = minutes * 60
    this.startedAt = now - minutes * 60_000 - (moving ? 0 : stoppedAgoS * 1000)
    this.lastMovingAt = moving ? now : now - stoppedAgoS * 1000
    this.lastAt = now
    this.lastMoving = moving
  }

  add(moving: boolean, at = Date.now()) {
    if (this.lastAt !== null && at < this.lastAt) return
    if (moving) {
      if (this.lastMovingAt === null || at - this.lastMovingAt >= BREAK_RESETS_MS) {
        this.seconds = 0
        this.startedAt = at
      } else if (this.lastMoving && this.lastAt !== null && at - this.lastAt <= READING_GAP_MS) {
        this.seconds += (at - this.lastAt) / 1000
      }
      this.lastMovingAt = at
    }
    this.lastAt = at
    this.lastMoving = moving
  }

  reset() {
    this.seconds = 0
    this.startedAt = this.lastMovingAt = this.lastAt = null
    this.lastMoving = false
  }

  state(advisoryMinutes: number, now = Date.now()): BeltRun {
    if (this.lastMovingAt === null || now - this.lastMovingAt >= BREAK_RESETS_MS) {
      return { seconds: 0, startedAt: null, running: false, advisoryMinutes, advisoryPassed: false }
    }
    const seconds = Math.floor(this.seconds)
    return {
      seconds,
      startedAt: this.startedAt === null ? null : toIso(new Date(this.startedAt)),
      running: this.lastMoving && this.lastAt !== null && now - this.lastAt <= READING_GAP_MS,
      advisoryMinutes,
      advisoryPassed: advisoryMinutes > 0 && seconds >= advisoryMinutes * 60,
    }
  }
}
