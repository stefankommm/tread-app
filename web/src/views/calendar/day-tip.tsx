import { Tooltip as TooltipPrimitive } from "@base-ui/react/tooltip"

import { TooltipContent } from "@/components/ui/tooltip"
import { GoalMark } from "@/components/walk/goal-mark"
import { sourceMeta, sourceSplit } from "@/components/walk/sources"
import type { DaySummary } from "@/lib/api-types"
import { formatDayLong, formatDistance, formatDuration, formatPercent, formatSteps, plural, type Units } from "@/lib/format"
import { cn } from "@/lib/utils"

import { dayTip } from "./tip-handles"

/** The day under the pointer: steps against the goal, distance, time on the treadmill, walks and where the steps came from. */
export function DayTip({ byDay, units }: { byDay: ReadonlyMap<string, DaySummary>; units: Units }) {
  return (
    <TooltipPrimitive.Root handle={dayTip} disableHoverablePopup>
      {({ payload }) => {
        if (!payload) return null
        const day = byDay.get(payload)
        return (
          <TooltipContent side="top" sideOffset={6} className="block w-60 max-w-none px-3 py-2.5 text-ui">
            <DayTipBody date={payload} day={day} units={units} />
          </TooltipContent>
        )
      }}
    </TooltipPrimitive.Root>
  )
}

function DayTipBody({ date, day, units }: { date: string; day: DaySummary | undefined; units: Units }) {
  const title = <p className="text-ui font-medium">{formatDayLong(date)}</p>
  if (!day || day.steps <= 0) {
    return (
      <>
        {title}
        <p className="mt-0.5 text-background/65">{day ? "No steps recorded" : "Loading…"}</p>
      </>
    )
  }
  const parts = sourceSplit(day)
  const ratio = day.steps / Math.max(1, day.goal)
  return (
    <div className="grid gap-2">
      <div className="flex items-center justify-between gap-3">
        {title}
        <GoalMark ratio={ratio} className="[--ring-track:color-mix(in_oklab,var(--background)_22%,transparent)]" />
      </div>
      <p className="-mt-1 flex items-baseline gap-1.5 tabular-nums">
        <span className="text-title">{formatSteps(day.steps)}</span>
        <span className="text-background/65">steps · {day.goalMet ? "goal reached" : `${formatPercent(ratio)} of ${formatSteps(day.goal)}`}</span>
      </p>
      <dl className="grid grid-cols-3 gap-2 border-t border-background/15 pt-2 tabular-nums">
        <TipStat label="Distance" value={formatDistance(day.distanceKm, units, 1)} />
        <TipStat label="Walked" value={day.walkingSeconds > 0 ? formatDuration(day.walkingSeconds) : "–"} />
        <TipStat label="Walks" value={day.sessions > 0 ? plural(day.sessions, "walk") : "–"} />
      </dl>
      <ul className="grid gap-1 border-t border-background/15 pt-2">
        {parts.map((p) => (
          <li key={p.source} className="flex items-center gap-2">
            <span aria-hidden className={cn("size-2 shrink-0 rounded-full", sourceMeta(p.source).dot)} />
            <span className="min-w-0 flex-1 truncate text-background/65">{sourceMeta(p.source).label}</span>
            <span className="tabular-nums">{formatSteps(p.steps)}</span>
          </li>
        ))}
      </ul>
    </div>
  )
}

function TipStat({ label, value }: { label: string; value: string }) {
  return (
    <div className="min-w-0">
      <dt className="text-caption text-background/60">{label}</dt>
      <dd className="truncate">{value}</dd>
    </div>
  )
}
