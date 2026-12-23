/** GET /api/stats for the mock, worked out from the summarised days the same way the app describes it. */
import type { DaySummary, PeriodTotal, SessionSummary, Stats } from "@/lib/api-types"
import { addDaysToKey, dayKey, parseDayKey } from "@/lib/dates"

function period(start: string, days: DaySummary[]): PeriodTotal {
  return {
    start,
    steps: sum(days, (d) => d.steps),
    distanceKm: Math.round(sum(days, (d) => d.distanceKm) * 10) / 10,
    energyKcal: sum(days, (d) => d.energyKcal),
    activeSeconds: sum(days, (d) => d.activeSeconds),
    daysActive: days.filter((d) => d.steps > 0).length,
    daysGoalMet: days.filter((d) => d.goalMet).length,
    walkingSeconds: sum(days, (d) => d.walkingSeconds),
  }
}

const sum = <T,>(items: T[], f: (item: T) => number) => items.reduce((a, x) => a + f(x), 0)

/** `days` oldest first, ending today; `sessions` all of them; `hourTreadmill` treadmill steps per hour per day. */
export function computeStats(days: DaySummary[], sessions: SessionSummary[], hourTreadmill: Map<string, number[]>): Stats {
  const today = days[days.length - 1].date
  const byDate = new Map(days.map((d) => [d.date, d]))
  const active = days.filter((d) => d.steps > 0)

  // The streak ends today, or yesterday while today is still under way.
  let streak = 0
  let cursor = byDate.get(today)?.goalMet ? today : addDaysToKey(today, -1)
  while (byDate.get(cursor)?.goalMet) {
    streak++
    cursor = addDaysToKey(cursor, -1)
  }
  let longest = 0
  let run = 0
  for (const d of days) {
    run = d.goalMet ? run + 1 : 0
    longest = Math.max(longest, run)
  }

  const best = active.reduce<DaySummary | null>((a, d) => (!a || d.steps > a.steps ? d : a), null)
  const longestSession = sessions.reduce<SessionSummary | null>((a, s) => (!a || s.activeSeconds > a.activeSeconds ? s : a), null)
  const last = (n: number) => days.slice(-n)

  const monday = (key: string) => {
    const d = parseDayKey(key)
    d.setDate(d.getDate() - ((d.getDay() + 6) % 7))
    return dayKey(d)
  }
  const weeks: PeriodTotal[] = []
  for (let i = 11; i >= 0; i--) {
    const start = addDaysToKey(monday(today), -7 * i)
    weeks.push(period(start, days.filter((d) => d.date >= start && d.date < addDaysToKey(start, 7))))
  }
  const months: PeriodTotal[] = []
  const t = parseDayKey(today)
  for (let i = 11; i >= 0; i--) {
    const first = new Date(t.getFullYear(), t.getMonth() - i, 1)
    const next = new Date(t.getFullYear(), t.getMonth() - i + 1, 1)
    months.push(period(dayKey(first), days.filter((d) => d.date >= dayKey(first) && d.date < dayKey(next))))
  }

  const twelveWeeks = last(84)
  const weekdayAvgSteps = Array.from({ length: 7 }, (_, wd) => {
    const same = twelveWeeks.filter((d) => (parseDayKey(d.date).getDay() + 6) % 7 === wd)
    return Math.round(sum(same, (d) => d.steps) / Math.max(1, same.length))
  })
  const thirty = last(30)
  const hourAvgSteps = Array.from({ length: 24 }, (_, h) => Math.round(sum(thirty, (d) => hourTreadmill.get(d.date)?.[h] ?? 0) / 30))

  return {
    lifetime: {
      steps: sum(days, (d) => d.steps),
      distanceKm: Math.round(sum(days, (d) => d.distanceKm) * 10) / 10,
      energyKcal: sum(days, (d) => d.energyKcal),
      activeSeconds: sum(days, (d) => d.activeSeconds),
      walkingSeconds: sum(days, (d) => d.walkingSeconds),
      sessions: sessions.length,
      daysActive: active.length,
      firstDay: active[0]?.date ?? null,
    },
    currentStreakDays: streak,
    longestStreakDays: longest,
    bestDay: best ? { date: best.date, steps: best.steps } : null,
    longestSession: longestSession
      ? {
          id: longestSession.id,
          startedAt: longestSession.startedAt,
          activeSeconds: longestSession.activeSeconds,
          steps: longestSession.steps,
          walkingSeconds: longestSession.walkingSeconds,
        }
      : null,
    avgSteps7: Math.round(sum(last(7), (d) => d.steps) / 7),
    avgSteps30: Math.round(sum(thirty, (d) => d.steps) / 30),
    weeks,
    months,
    weekdayAvgSteps,
    hourAvgSteps,
  }
}
