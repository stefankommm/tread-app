/** Pure arithmetic behind the Trends charts, kept apart from the drawing so each chart stays a picture of its data. */
import type { DaySummary, Settings, SourceTotals, StepSource } from "@/lib/api-types"
import { addDaysToKey, parseDayKey } from "@/lib/dates"
import { sourceSplit } from "@/components/walk/sources"

/** The first day of the week holding `key`, for a week starting on Monday or Sunday. */
export function weekStart(key: string, weekStartsOn: Settings["weekStartsOn"]): string {
  const weekday = parseDayKey(key).getDay() // 0 is Sunday
  const back = weekStartsOn === "monday" ? (weekday + 6) % 7 : weekday
  return addDaysToKey(key, -back)
}

/**
 * The days Trends asks for: 53 whole weeks ending with the current one, enough for the year heatmap, and the
 * daily chart's 90 days plus the six before them that its first rolling average needs.
 */
export function trendRange(today: string, weekStartsOn: Settings["weekStartsOn"]): { from: string; to: string } {
  return { from: addDaysToKey(weekStart(today, weekStartsOn), -52 * 7), to: today }
}

export type DailyPoint = { date: string; steps: number; avg: number; goal: number; met: boolean }

/**
 * The last `count` days with the average of the seven days ending on each. `days` is oldest first and must reach
 * six days further back than `count`; days before the first ever data count as zero, as the API's averages do.
 */
export function dailyPoints(days: DaySummary[], count: number): DailyPoint[] {
  const start = Math.max(0, days.length - count)
  return days.slice(start).map((d, i) => {
    const window = days.slice(Math.max(0, start + i - 6), start + i + 1)
    return { date: d.date, steps: d.steps, avg: window.reduce((a, w) => a + w.steps, 0) / window.length, goal: d.goal, met: d.goalMet }
  })
}

/**
 * How often the goal was met over the last `count` days, counting only from the first day with any steps: someone
 * who started last week has not missed the three weeks before.
 */
export function goalRate(days: DaySummary[], count: number, firstDay: string | null): { met: number; of: number } {
  const recent = days.slice(-count).filter((d) => !firstDay || d.date >= firstDay)
  return { met: recent.filter((d) => d.goalMet).length, of: recent.length }
}

export type SplitWeek = { start: string; treadmill: number; phone: number; manual: number }

/**
 * Merged steps by source, per week, for the last `weeks` weeks. Each day is split first (merging is per day, so a
 * week's raw source totals would count the pocketed phone twice) and the parts are added up.
 */
export function splitByWeek(days: DaySummary[], weekStartsOn: Settings["weekStartsOn"], weeks: number): SplitWeek[] {
  const out = new Map<string, SplitWeek>()
  for (const day of days) {
    const start = weekStart(day.date, weekStartsOn)
    const week = out.get(start) ?? { start, treadmill: 0, phone: 0, manual: 0 }
    for (const part of sourceSplit(day)) {
      if (part.source === "treadmill") week.treadmill += part.steps
      else if (part.source === "manual") week.manual += part.steps
      else week.phone += part.steps
    }
    out.set(start, week)
  }
  return [...out.values()].slice(-weeks)
}

/**
 * The split over many days as one day-shaped total, for SourceBar and SourceLegend: the sum of each day's own split,
 * so it shows what the merged history shows.
 */
export function splitTotal(days: DaySummary[]): Pick<DaySummary, "steps" | "bySource"> {
  const bySource: Partial<Record<StepSource, SourceTotals>> = {}
  let steps = 0
  for (const day of days) {
    steps += day.steps
    for (const part of sourceSplit(day)) {
      const source = part.source as StepSource
      const t = bySource[source] ?? { steps: 0, distanceKm: 0, energyKcal: 0, activeSeconds: 0, walkingSeconds: 0 }
      t.steps += part.steps
      bySource[source] = t
    }
  }
  return { steps, bySource }
}

/** The index of the largest value, or -1 when all are zero. */
export function peakIndex(values: number[]): number {
  let best = -1
  values.forEach((v, i) => {
    if (v > 0 && (best < 0 || v > values[best])) best = i
  })
  return best
}

/**
 * Round axis ticks from zero past `top`, at most five of them, on a 1-2-2.5-5 step: 0, 5k, 10k, 15k rather than
 * recharts' own 0, 5.5k, 11k, which read as noise next to a 10,000 goal.
 */
export function niceTicks(top: number): number[] {
  const magnitude = 10 ** Math.floor(Math.log10(Math.max(1, top / 4)))
  const step = [1, 2, 2.5, 5, 10].map((m) => m * magnitude).find((s) => top / s <= 4) ?? 10 * magnitude
  return Array.from({ length: Math.ceil(top / step) + 1 }, (_, i) => i * step)
}
