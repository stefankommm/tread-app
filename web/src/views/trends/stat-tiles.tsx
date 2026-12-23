import { ArrowDownRight, ArrowUpRight } from "lucide-react"
import type { ReactNode } from "react"

import { Skeleton } from "@/components/ui/skeleton"
import { StatStrip } from "@/components/walk/stat-strip"
import type { Stats } from "@/lib/api-types"
import { distanceParts, durationParts, formatDayShort, formatPercent, formatSteps, plural, type Units } from "@/lib/format"
import { cn } from "@/lib/utils"

/** One headline number in its own card: the caption over it, a muted line under it. */
function Tile({ label, value, unit, hint }: { label: string; value: ReactNode | undefined; unit?: string; hint?: ReactNode }) {
  return (
    <div className="flex min-w-0 flex-col rounded-xl border bg-card px-4 py-3.5 shadow-xs">
      <p className="truncate text-ui text-muted-foreground">{label}</p>
      {value === undefined ? (
        <Skeleton className="mt-2 h-7 w-24" />
      ) : (
        <p className="mt-1 flex items-baseline gap-1 text-display whitespace-nowrap tabular-nums">
          {value}
          {unit && <span className="text-ui font-normal text-muted-foreground">{unit}</span>}
        </p>
      )}
      <div className="mt-1 min-h-5 truncate text-ui text-muted-foreground tabular-nums">{value === undefined ? <Skeleton className="mt-1 h-3.5 w-28" /> : hint}</div>
    </div>
  )
}

/** "▲ 12% on the month": how the last week compares with the last 30 days. Under 3% either way says nothing. */
function Change({ now, before }: { now: number; before: number }) {
  if (before <= 0) return null
  const change = now / before - 1
  if (Math.abs(change) < 0.03) return <>about the same as the month</>
  const Icon = change > 0 ? ArrowUpRight : ArrowDownRight
  return (
    <span className="inline-flex items-center gap-0.5">
      <Icon aria-hidden className={cn("size-3.5", change > 0 ? "text-primary" : "text-muted-foreground")} />
      <span className="sr-only">{change > 0 ? "up" : "down"}</span>
      {formatPercent(Math.abs(change))} on the month
    </span>
  )
}

/**
 * The four numbers at the top of Trends: the 7-day average against the 30-day one, the best day, the streak, and
 * how often the goal was met lately. `stats` null while loading; `rate` is goalRate() over the last 30 days.
 */
export function StatTiles({ stats, rate, thisYear }: { stats: Stats | null; rate: { met: number; of: number } | null; thisYear: string }) {
  const best = stats?.bestDay
  return (
    <div className="grid grid-cols-2 gap-3 @3xl:grid-cols-4 @3xl:gap-4">
      <Tile
        label="7-day average"
        value={stats ? formatSteps(stats.avgSteps7) : undefined}
        hint={stats && <Change now={stats.avgSteps7} before={stats.avgSteps30} />}
      />
      <Tile
        label="Best day"
        value={stats ? (best ? formatSteps(best.steps) : "–") : undefined}
        hint={best && (best.date.startsWith(thisYear) ? formatDayShort(best.date) : `${formatDayShort(best.date)}, ${best.date.slice(0, 4)}`)}
      />
      <Tile
        label="Streak"
        value={stats ? stats.currentStreakDays : undefined}
        unit={stats ? (stats.currentStreakDays === 1 ? "day" : "days") : undefined}
        hint={stats && (stats.longestStreakDays > 0 ? `Longest ${plural(stats.longestStreakDays, "day")}` : "Reach the goal to start one")}
      />
      <Tile
        label="Goal reached"
        value={rate ? (rate.of ? formatPercent(rate.met / rate.of) : "–") : undefined}
        hint={rate && `${rate.met} of the last ${plural(rate.of, "day")}`}
      />
    </div>
  )
}

/** Everything ever recorded, in one strip: steps, distance, time walked on the treadmill, walks, days. */
export function Lifetime({ stats, units }: { stats: Stats | null; units: Units }) {
  const l = stats?.lifetime
  const distance = l ? distanceParts(l.distanceKm, units, l.distanceKm >= 100 ? 0 : 1) : undefined
  const time = l ? durationParts(l.walkingSeconds) : undefined
  return (
    <section aria-labelledby="trends-lifetime" className="rounded-xl border bg-card px-4 pt-4 pb-1 shadow-xs">
      <header className="flex flex-wrap items-baseline justify-between gap-x-4">
        <h2 id="trends-lifetime" className="text-title">
          All time
        </h2>
        <p className="text-ui text-muted-foreground tabular-nums">{l?.firstDay ? `Since ${formatDayShort(l.firstDay)}, ${l.firstDay.slice(0, 4)}` : ""}</p>
      </header>
      <StatStrip
        inset="plain"
        size="display"
        className="flex-wrap @3xl:flex-nowrap"
        items={[
          { key: "steps", label: "Steps", value: l && formatSteps(l.steps) },
          { key: "distance", label: "Distance", value: distance?.value, unit: distance?.unit },
          { key: "time", label: "Time walked", value: time?.value, unit: time?.unit },
          { key: "walks", label: "Walks", value: l && formatSteps(l.sessions) },
          { key: "days", label: "Days with steps", value: l && formatSteps(l.daysActive) },
        ]}
      />
    </section>
  )
}
