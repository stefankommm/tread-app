/**
 * A believable walking history for the mock: 120 days of phone steps through the day, treadmill sessions on most
 * workdays, a week away with nothing, a manual entry or two, and a streak running into today. Deterministic per
 * day (seeded by the date), so screenshots are stable.
 *
 * Per hour it keeps what each source counted: `t` treadmill, `p` the phone away from the treadmill, `overlap` the
 * phone in a pocket on the treadmill (counted twice by the sources, once after merging). Merged steps in an hour are
 * t + p, which is what the app's per-minute "max across sources" rule gives for this shape of data.
 */
import type { DaySummary, HourBucket, ManualEntry, SessionSummary, SourceTotals, StepSource } from "@/lib/api-types"
import { addDaysToKey, parseDayKey } from "@/lib/dates"

export interface MockHour {
  t: number
  p: number
  overlap: number
}

export interface MockDay {
  date: string
  hours: MockHour[]
  sessions: SessionSummary[]
  manual: ManualEntry[]
}

export const STRIDE_M = 0.7
export const DEVICE = { id: 1, name: "CyberPad" }

/** Steps a minute at a speed, close to what the URTM028 counted (84/min at 2.5 km/h, 95 at 3.0). */
export const cadence = (kmh: number) => 29 + 22 * kmh
/** kcal a minute at a speed, close to the pad's own figures. */
export const kcalPerMinute = (kmh: number) => 1.1 * kmh - 0.1

function seeded(key: string) {
  let h = 2166136261
  for (const c of key) h = Math.imul(h ^ c.charCodeAt(0), 16777619)
  return () => {
    h += 0x6d2b79f5
    let t = h
    t = Math.imul(t ^ (t >>> 15), t | 1)
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61)
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296
  }
}

let nextSessionId = 1
let nextManualId = 1

export function newSessionId() {
  return nextSessionId++
}

const emptyHours = (): MockHour[] => Array.from({ length: 24 }, () => ({ t: 0, p: 0, overlap: 0 }))

function iso(date: string, minutes: number): string {
  const d = parseDayKey(date)
  d.setMinutes(minutes)
  return toIso(d)
}

/** An ISO time with the local offset, as the app writes them. */
export function toIso(d: Date): string {
  const off = -d.getTimezoneOffset()
  const sign = off >= 0 ? "+" : "-"
  const pad = (n: number) => String(Math.floor(Math.abs(n))).padStart(2, "0")
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}${sign}${pad(off / 60)}:${pad(off % 60)}`
}

/**
 * A finished treadmill session from `startMin` (minutes after midnight), spread over the day's hours: `minutes` of
 * walking, then `emptyMinutes` of the belt running with nobody on it (it adds belt time, distance and energy, as the
 * pad counts them, but no steps). `interruptions` is how often the link dropped and came back during it.
 */
export function addSession(
  day: MockDay,
  startMin: number,
  minutes: number,
  kmh: number,
  phoneInPocket: boolean,
  { emptyMinutes = 0, interruptions = 0, deviceId = DEVICE.id, deviceName = DEVICE.name } = {},
): SessionSummary {
  const beltMinutes = minutes + emptyMinutes
  const steps = Math.round(cadence(kmh) * minutes)
  const distanceKm = Math.round(((kmh * beltMinutes) / 60) * 100) / 100
  for (let m = 0; m < minutes; m++) {
    const hour = Math.floor((startMin + m) / 60)
    if (hour > 23) break
    day.hours[hour].t += cadence(kmh)
    if (phoneInPocket) day.hours[hour].overlap += cadence(kmh) * 0.9
  }
  for (const h of day.hours) {
    h.t = Math.round(h.t)
    h.overlap = Math.round(h.overlap)
  }
  const session: SessionSummary = {
    id: newSessionId(),
    deviceId,
    deviceName,
    startedAt: iso(day.date, startMin),
    endedAt: iso(day.date, startMin + beltMinutes + 1),
    live: false,
    activeSeconds: beltMinutes * 60,
    steps,
    distanceKm,
    energyKcal: Math.round(kcalPerMinute(kmh) * beltMinutes),
    avgSpeedKmh: kmh,
    maxSpeedKmh: Math.round((kmh + 0.4) * 10) / 10,
    stepsEstimated: false,
    note: null,
    walkingSeconds: minutes * 60,
    interruptions,
    // The mock's pad is flat: Tread's energy is the pad's own.
    deviceEnergyKcal: Math.round(kcalPerMinute(kmh) * beltMinutes),
    inclinePercent: 0,
    inclineMixed: false,
  }
  day.sessions.push(session)
  return session
}

/**
 * Generates the history. Today is generated only up to `nowMinute` (minutes after midnight) and, when
 * `todaySteps` is given, its phone steps are scaled so the day reaches that total before any live walk.
 */
export function generateHistory(todayKey: string, nowMinute: number, todaySteps: number | null, days = 120): Map<string, MockDay> {
  const out = new Map<string, MockDay>()
  for (let back = days - 1; back >= 0; back--) {
    const date = addDaysToKey(todayKey, -back)
    const day: MockDay = { date, hours: emptyHours(), sessions: [], manual: [] }
    out.set(date, day)
    // A week away with the phone switched off and no treadmill.
    if (back >= 41 && back <= 47) continue
    const rand = seeded(date)
    const weekday = parseDayKey(date).getDay()
    const weekend = weekday === 0 || weekday === 6
    const lastHour = back === 0 ? Math.floor(nowMinute / 60) : 23

    // The phone through the day: a little in the morning, more around lunch and the evening.
    for (let h = 7; h <= Math.min(22, lastHour); h++) {
      if (rand() < 0.35) continue
      const peak = h === 12 || h === 13 || h === 18 || h === 19 ? 2.2 : 1
      const part = back === 0 && h === lastHour ? (nowMinute % 60) / 60 : 1
      day.hours[h].p = Math.round((180 + rand() * 520) * peak * (weekend ? 1.6 : 1) * part)
    }

    // The treadmill on most workdays: one to three walks between 9 and 17.
    const walks = weekend ? (rand() < 0.3 ? 1 : 0) : rand() < 0.15 ? 0 : 1 + Math.floor(rand() * 2.6)
    const pocket = rand() < 0.5
    // A second stream for what the walks went through, so the walks themselves stay the same as before it existed.
    const belt = seeded(`${date}:belt`)
    let at = 9 * 60 + Math.floor(rand() * 60)
    for (let i = 0; i < walks; i++) {
      const minutes = 20 + Math.floor(rand() * 45)
      const kmh = Math.round((2.5 + rand() * 1.6) * 10) / 10
      if (at + minutes > 17.5 * 60) break
      if (back === 0 && at + minutes > nowMinute - 10) break
      // Now and then the belt was left running for a few minutes after stepping off, or the link dropped briefly.
      const emptyMinutes = belt() < 0.3 ? 2 + Math.floor(belt() * 4) : 0
      const interruptions = belt() < 0.15 ? 1 + Math.floor(belt() * 2) : 0
      addSession(day, at, minutes, kmh, pocket, { emptyMinutes, interruptions })
      at += minutes + 60 + Math.floor(rand() * 120)
    }

    // A hike once, and a forgotten-phone afternoon: what manual entries are for.
    if (back === 23) day.manual.push({ id: nextManualId++, date, steps: 6200, note: "Hike, phone stayed in the car" })
    if (back === 58) day.manual.push({ id: nextManualId++, date, steps: 2500, note: null })

    // The last few days reached the goal, so there is a streak to show.
    if (back >= 1 && back <= 6) topUp(day, 10_400 + Math.floor(rand() * 2600))
  }
  const today = out.get(todayKey)
  if (today && todaySteps !== null) scaleToday(today, todaySteps, nowMinute)
  return out
}

/** Raises a day's phone steps until it reaches `total`. */
function topUp(day: MockDay, total: number) {
  const now = mergedSteps(day)
  if (now >= total) return
  const awake = day.hours.filter((_, h) => h >= 8 && h <= 21)
  const each = Math.ceil((total - now) / awake.length)
  for (const h of awake) h.p += each
}

function scaleToday(day: MockDay, total: number, nowMinute: number) {
  const treadmill = day.hours.reduce((a, h) => a + h.t, 0)
  if (total <= 0) {
    day.hours = emptyHours()
    day.sessions = []
    return
  }
  if (treadmill > total * 0.6) {
    // Too much treadmill for the total asked: one morning walk carries about 45% of the day instead.
    day.hours = emptyHours()
    day.sessions = []
    const minutes = Math.round((total * 0.45) / cadence(3))
    if (minutes >= 5 && 9 * 60 + 30 + minutes < nowMinute) addSession(day, 9 * 60 + 30, minutes, 3, false)
  }
  const want = total - day.hours.reduce((a, h) => a + h.t, 0)
  const lastHour = Math.floor(nowMinute / 60)
  const sofar = day.hours.map((h, i) => ({ h, i })).filter(({ i }) => i <= lastHour)
  // Before 7 in the morning the asked total still has to show (the audit runs at night): it goes into the hours so far.
  const awake = lastHour >= 7 ? sofar.filter(({ i }) => i >= 7) : sofar
  const weights = awake.map(({ i }) => (i === 12 || i === 13 ? 2 : i === lastHour ? 0.4 : 1))
  const sum = weights.reduce((a, b) => a + b, 0) || 1
  let left = want
  awake.forEach(({ h }, k) => {
    const v = k === awake.length - 1 ? left : Math.round((want * weights[k]) / sum)
    h.p = Math.max(0, v)
    left -= v
  })
}

export function mergedSteps(day: MockDay): number {
  return day.hours.reduce((a, h) => a + h.t + h.p, 0) + day.manual.reduce((a, m) => a + m.steps, 0)
}

/**
 * The day as the API sums it up. `live` adds the walk being recorded: its steps per hour and its totals, which are
 * not in `day.sessions` until it ends.
 */
export function summarize(day: MockDay, goal: number, live?: { hours: number[]; session: SessionSummary }): DaySummary {
  const hours = day.hours.map((h, i) => ({ ...h, t: h.t + (live?.hours[i] ?? 0) }))
  const sessions = live ? [...day.sessions, live.session] : day.sessions
  const t = hours.reduce((a, h) => a + h.t, 0)
  const p = hours.reduce((a, h) => a + h.p, 0)
  const overlap = hours.reduce((a, h) => a + h.overlap, 0)
  const manual = day.manual.reduce((a, m) => a + m.steps, 0)
  const steps = t + p + manual
  const sessionDistance = sessions.reduce((a, s) => a + s.distanceKm, 0)
  const sessionEnergy = sessions.reduce((a, s) => a + s.energyKcal, 0)
  const activeSeconds = sessions.reduce((a, s) => a + s.activeSeconds, 0)
  const walkingSeconds = sessions.reduce((a, s) => a + s.walkingSeconds, 0)
  const phoneKm = ((p + overlap) * STRIDE_M) / 1000
  const bySource: Partial<Record<StepSource, SourceTotals>> = {}
  if (t > 0) bySource.treadmill = { steps: t, distanceKm: round2(sessionDistance), energyKcal: Math.round(sessionEnergy), activeSeconds, walkingSeconds }
  if (p + overlap > 0)
    bySource["apple-health"] = { steps: p + overlap, distanceKm: round2(phoneKm), energyKcal: Math.round((p + overlap) * 0.04), activeSeconds: 0, walkingSeconds: 0 }
  // As the backend (Tread.Activity/DayMerger): steps added by hand count as steps only, with no distance or energy.
  if (manual > 0) bySource.manual = { steps: manual, distanceKm: 0, energyKcal: 0, activeSeconds: 0, walkingSeconds: 0 }
  return {
    date: day.date,
    steps,
    distanceKm: round2(sessionDistance + (p * STRIDE_M) / 1000),
    energyKcal: Math.round(sessionEnergy + p * 0.04),
    activeSeconds,
    sessions: sessions.length,
    goal,
    goalMet: steps >= goal,
    bySource,
    walkingSeconds,
  }
}

export function hourBuckets(day: MockDay, live?: number[]): HourBucket[] {
  return day.hours.map((h, hour) => {
    const t = h.t + (live?.[hour] ?? 0)
    const bySource: Partial<Record<StepSource, number>> = {}
    if (t) bySource.treadmill = t
    if (h.p + h.overlap) bySource["apple-health"] = h.p + h.overlap
    return { hour, steps: t + h.p, bySource }
  })
}

export const round2 = (v: number) => Math.round(v * 100) / 100
