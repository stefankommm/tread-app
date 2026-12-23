/**
 * How numbers, amounts and dates read in the app. English, with a fixed locale: the Mac's own locale would print
 * "98,5" and mix separators into an English page. The API always speaks metric (km, km/h); `units` only changes
 * what is shown.
 *
 * The *Parts functions give the number and the unit apart, so a big number can carry a small unit:
 *   const d = distanceParts(4.62, units)   // { value: "4.6", unit: "km" }
 */
import type { Settings } from "@/lib/api-types"
import { dayKey, parseDayKey } from "@/lib/dates"

export type Units = Settings["units"]

const LOCALE = "en-US"
const KM_PER_MILE = 1.609344

const integer = new Intl.NumberFormat(LOCALE, { maximumFractionDigits: 0 })
const oneDecimal = new Intl.NumberFormat(LOCALE, { minimumFractionDigits: 1, maximumFractionDigits: 1 })
const twoDecimals = new Intl.NumberFormat(LOCALE, { minimumFractionDigits: 2, maximumFractionDigits: 2 })
const compact = new Intl.NumberFormat(LOCALE, { notation: "compact", maximumFractionDigits: 1 })

export type Parts = { value: string; unit: string }

/** "6,412". */
export function formatSteps(steps: number): string {
  return integer.format(Math.round(steps))
}

/** "12.8k": for axes and tight cells only. */
export function formatCompact(value: number): string {
  return compact.format(value)
}

/** A plain number with thousands separators and at most `digits` decimals. */
export function formatNumber(value: number, digits = 0): string {
  return new Intl.NumberFormat(LOCALE, { maximumFractionDigits: digits }).format(value)
}

/** "64%". */
export function formatPercent(ratio: number): string {
  return `${integer.format(Math.round(ratio * 100))}%`
}

/** Kilometres or miles. Two decimals under 10 (a short walk moves in hundredths), one above. */
export function distanceParts(km: number, units: Units, digits?: number): Parts {
  const value = units === "imperial" ? km / KM_PER_MILE : km
  const format = digits === undefined ? (value < 10 ? twoDecimals : oneDecimal) : digits === 1 ? oneDecimal : digits === 2 ? twoDecimals : integer
  return { value: format.format(value), unit: units === "imperial" ? "mi" : "km" }
}

/** "4.62 km". */
export function formatDistance(km: number, units: Units, digits?: number): string {
  const p = distanceParts(km, units, digits)
  return `${p.value} ${p.unit}`
}

/** A speed given in km/h, shown in km/h or mph with one decimal. */
export function speedParts(kmh: number, units: Units): Parts {
  return units === "imperial" ? { value: oneDecimal.format(kmh / KM_PER_MILE), unit: "mph" } : { value: oneDecimal.format(kmh), unit: "km/h" }
}

/** "3.5 km/h". */
export function formatSpeed(kmh: number, units: Units): string {
  const p = speedParts(kmh, units)
  return `${p.value} ${p.unit}`
}

/** The speed value alone, for presets and slider ticks: "3.5". */
export function formatSpeedValue(kmh: number, units: Units): string {
  return speedParts(kmh, units).value
}

/**
 * Minutes per km or mile from an average speed: "17:08". Null when there is no meaningful pace (standing, or
 * slower than 99 minutes per unit), so the caller can show a dash.
 */
export function paceParts(avgKmh: number, units: Units): Parts | null {
  const perHour = units === "imperial" ? avgKmh / KM_PER_MILE : avgKmh
  if (perHour <= 0) return null
  const seconds = Math.round(3600 / perHour)
  if (seconds >= 99 * 60) return null
  return { value: `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, "0")}`, unit: units === "imperial" ? "/mi" : "/km" }
}

/** "17:08 /km", or "–" without a pace. */
export function formatPace(avgKmh: number, units: Units): string {
  const p = paceParts(avgKmh, units)
  return p ? `${p.value} ${p.unit}` : "–"
}

/** "212 kcal". */
export function energyParts(kcal: number): Parts {
  return { value: integer.format(Math.round(kcal)), unit: "kcal" }
}

export function formatEnergy(kcal: number): string {
  return `${integer.format(Math.round(kcal))} kcal`
}

/** A length of time in words: "40 s", "23 min", "1 h 05 min". */
export function formatDuration(seconds: number): string {
  const s = Math.max(0, Math.round(seconds))
  if (s < 60) return `${s} s`
  const minutes = Math.floor(s / 60)
  if (minutes < 60) return `${minutes} min`
  return `${Math.floor(minutes / 60)} h ${String(minutes % 60).padStart(2, "0")} min`
}

/** The same, as number and unit for a stat: { "1:05", "h" } or { "23", "min" }. */
export function durationParts(seconds: number): Parts {
  const minutes = Math.floor(Math.max(0, seconds) / 60)
  if (minutes < 60) return { value: integer.format(minutes), unit: "min" }
  return { value: `${Math.floor(minutes / 60)}:${String(minutes % 60).padStart(2, "0")}`, unit: "h" }
}

/** A running clock: "4:07", "23:05", "1:04:07". */
export function formatClock(seconds: number): string {
  const s = Math.max(0, Math.floor(seconds))
  const h = Math.floor(s / 3600)
  const m = Math.floor((s % 3600) / 60)
  const sec = String(s % 60).padStart(2, "0")
  return h > 0 ? `${h}:${String(m).padStart(2, "0")}:${sec}` : `${m}:${sec}`
}

// ---- dates and times --------------------------------------------------------------------------------------

const time = new Intl.DateTimeFormat(LOCALE, { hour: "2-digit", minute: "2-digit", hourCycle: "h23" })
const dayLong = new Intl.DateTimeFormat(LOCALE, { weekday: "long", month: "long", day: "numeric" })
const dayFull = new Intl.DateTimeFormat(LOCALE, { weekday: "long", month: "long", day: "numeric", year: "numeric" })
const dayShort = new Intl.DateTimeFormat(LOCALE, { month: "short", day: "numeric" })
const monthYear = new Intl.DateTimeFormat(LOCALE, { month: "long", year: "numeric" })
const weekdayShort = new Intl.DateTimeFormat(LOCALE, { weekday: "short" })
const weekdayNarrow = new Intl.DateTimeFormat(LOCALE, { weekday: "narrow" })

const toDate = (value: string | Date) => (value instanceof Date ? value : value.length === 10 ? parseDayKey(value) : new Date(value))

/** "14:05", 24-hour. Takes an ISO time or a Date. */
export function formatTime(value: string | Date): string {
  return time.format(toDate(value))
}

/** "14:05–14:48". */
export function formatTimeRange(start: string | Date, end: string | Date): string {
  return `${formatTime(start)}–${formatTime(end)}`
}

/** "Wednesday, November 25". Takes a "YYYY-MM-DD" day, an ISO time or a Date. */
export function formatDayLong(value: string | Date): string {
  return dayLong.format(toDate(value))
}

/** "Wednesday, November 25, 2026". */
export function formatDayFull(value: string | Date): string {
  return dayFull.format(toDate(value))
}

/** "Nov 25". */
export function formatDayShort(value: string | Date): string {
  return dayShort.format(toDate(value))
}

/** "November 2026". */
export function formatMonthYear(value: string | Date): string {
  return monthYear.format(toDate(value))
}

/** "Wed". */
export function formatWeekday(value: string | Date): string {
  return weekdayShort.format(toDate(value))
}

/** "W". */
export function formatWeekdayLetter(value: string | Date): string {
  return weekdayNarrow.format(toDate(value))
}

/** "just now", "5 min ago", "3 h ago", "yesterday", "Nov 12". `now` in epoch ms (useNow()). */
export function formatAgo(value: string | Date, now: number): string {
  const then = toDate(value)
  const minutes = Math.floor((now - then.getTime()) / 60_000)
  if (minutes < 1) return "just now"
  if (minutes < 60) return `${minutes} min ago`
  const today = new Date(now)
  if (dayKey(then) === dayKey(today)) return `${Math.floor(minutes / 60)} h ago`
  today.setDate(today.getDate() - 1)
  if (dayKey(then) === dayKey(today)) return "yesterday"
  return formatDayShort(then)
}

/** "1 day", "3 days". */
export function plural(count: number, one: string, many = `${one}s`): string {
  return `${integer.format(count)} ${count === 1 ? one : many}`
}
