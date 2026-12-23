/** Local calendar days as the API writes them ("YYYY-MM-DD"), and back. Always local time, never UTC. */

/** The local day of `date` as "YYYY-MM-DD". */
export function dayKey(date: Date): string {
  return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, "0")}-${String(date.getDate()).padStart(2, "0")}`
}

/** Local midnight of a "YYYY-MM-DD" day. (`new Date("2026-11-25")` would be UTC midnight: the wrong day west of it.) */
export function parseDayKey(key: string): Date {
  const [y, m, d] = key.split("-").map(Number)
  return new Date(y, m - 1, d)
}

/** The day `days` after (or before, when negative) a "YYYY-MM-DD" day. */
export function addDaysToKey(key: string, days: number): string {
  const date = parseDayKey(key)
  date.setDate(date.getDate() + days)
  return dayKey(date)
}

/** True for a "YYYY-MM-DD" string that is a real day. */
export function isDayKey(value: unknown): value is string {
  if (typeof value !== "string" || !/^\d{4}-\d{2}-\d{2}$/.test(value)) return false
  return dayKey(parseDayKey(value)) === value
}
