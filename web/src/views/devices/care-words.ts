import { Brush, Droplet, NotebookPen, Wrench, type LucideIcon } from "lucide-react"

import type { LubricationState, MaintenanceKind } from "@/lib/api-types"
import { formatDayShort, formatNumber, plural, type Units } from "@/lib/format"

export const KM_PER_MILE = 1.609344

/** The kinds of log entries, as the log lists them and the form offers them. */
export const KIND_WORDS: Record<MaintenanceKind, { label: string; option: string; icon: LucideIcon }> = {
  lubrication: { label: "Lubricated", option: "Lubricated the belt", icon: Droplet },
  "belt-adjust": { label: "Belt adjusted", option: "Adjusted the belt", icon: Wrench },
  cleaning: { label: "Cleaned", option: "Cleaned it", icon: Brush },
  note: { label: "Note", option: "A note", icon: NotebookPen },
}

export const KINDS: MaintenanceKind[] = ["lubrication", "belt-adjust", "cleaning", "note"]

export const STATE_WORDS: Record<LubricationState, { label: string; tone: "neutral" | "warning" }> = {
  ok: { label: "Fine", tone: "neutral" },
  soon: { label: "Due soon", tone: "warning" },
  due: { label: "Due now", tone: "warning" },
  overdue: { label: "Overdue", tone: "warning" },
}

/** The odometer's distance: one decimal, thousands separated ("1,204.6"), in km or miles. */
export function odometerDistance(km: number, units: Units): { value: string; unit: string } {
  const v = units === "imperial" ? km / KM_PER_MILE : km
  return { value: formatNumber(Math.floor(v * 10) / 10, 1).replace(/^(\d[\d,]*)$/, "$1.0"), unit: units === "imperial" ? "mi" : "km" }
}

/** A short distance in words, whole km or miles ("114 km"). */
export function shortDistance(km: number, units: Units): string {
  const v = units === "imperial" ? km / KM_PER_MILE : km
  return `${formatNumber(Math.round(Math.abs(v)))} ${units === "imperial" ? "mi" : "km"}`
}

/** Belt hours: one decimal under 100, whole above ("94.2", "1,204"). */
export function hoursValue(hours: number): string {
  return hours < 100 ? formatNumber(Math.floor(hours * 10) / 10, 1).replace(/^(\d+)$/, "$1.0") : formatNumber(Math.floor(hours))
}

/** "14 months", "38 days", "1 day": how long until (or since) a day, in the unit that reads best. */
export function spanWords(days: number): string {
  const d = Math.abs(days)
  if (d >= 60) return plural(Math.round(d / 30.44), "month")
  return plural(d, "day")
}

/** "Jan 26, 2026". */
export function dayWithYear(day: string): string {
  return `${formatDayShort(day)}, ${day.slice(0, 4)}`
}
