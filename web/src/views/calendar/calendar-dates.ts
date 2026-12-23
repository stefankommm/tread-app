/**
 * The calendar's arithmetic on "YYYY-MM-DD" days and "YYYY-MM" months, always in local time (lib/dates.ts). Plain
 * string keys rather than Dates: they compare with < and >, and they are what the address and the API carry.
 */
import type { Settings } from "@/lib/api-types"
import { addDaysToKey, dayKey, parseDayKey } from "@/lib/dates"

export type WeekStart = Settings["weekStartsOn"]

/** The month a day is in: "2026-11-25" → "2026-11". */
export const monthOf = (day: string) => day.slice(0, 7)

/** The month `n` months after (before, when negative) a "YYYY-MM" month. */
export function addMonths(month: string, n: number): string {
  const [y, m] = month.split("-").map(Number)
  return dayKey(new Date(y, m - 1 + n, 1)).slice(0, 7)
}

/** The first day of the week `day` is in. */
export function startOfWeek(day: string, weekStart: WeekStart): string {
  const weekday = parseDayKey(day).getDay()
  return addDaysToKey(day, -(weekStart === "monday" ? (weekday + 6) % 7 : weekday))
}

/** The seven days of the week `day` is in. */
export function weekOf(day: string, weekStart: WeekStart): string[] {
  const first = startOfWeek(day, weekStart)
  return Array.from({ length: 7 }, (_, i) => addDaysToKey(first, i))
}

/**
 * The month as six full weeks: always 42 days, so the grid never changes height from one month to the next
 * (VybookujTo's generateCalendarDays).
 */
export function monthWeeks(month: string, weekStart: WeekStart): string[][] {
  const first = startOfWeek(`${month}-01`, weekStart)
  return Array.from({ length: 6 }, (_, w) => Array.from({ length: 7 }, (_, d) => addDaysToKey(first, w * 7 + d)))
}

/** The same day of the month in another month, or that month's last day when it is shorter (Jan 31 → Feb 28). */
export function sameDayIn(day: string, month: string): string {
  const [y, m] = month.split("-").map(Number)
  const last = new Date(y, m, 0).getDate()
  return `${month}-${String(Math.min(Number(day.slice(8)), last)).padStart(2, "0")}`
}

export function isWeekend(day: string): boolean {
  const weekday = parseDayKey(day).getDay()
  return weekday === 0 || weekday === 6
}

/** The ISO 8601 week number (weeks start on Monday, week 1 holds the year's first Thursday). */
export function isoWeek(day: string): number {
  const date = parseDayKey(day)
  date.setDate(date.getDate() + 3 - ((date.getDay() + 6) % 7))
  const firstThursday = new Date(date.getFullYear(), 0, 4)
  return 1 + Math.round(((date.getTime() - firstThursday.getTime()) / 86_400_000 - 3 + ((firstThursday.getDay() + 6) % 7)) / 7)
}

/** Minutes after local midnight of `day` for an ISO time, clamped to the day (a walk across midnight is cut). */
export function minuteOfDay(iso: string, day: string): number {
  const minutes = (new Date(iso).getTime() - parseDayKey(day).getTime()) / 60_000
  return Math.min(1440, Math.max(0, minutes))
}
