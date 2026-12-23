import { HEAT_LABEL, type HeatLevel } from "@/components/walk/day-heat"
import { HeatSquare } from "@/components/walk/heat-square"
import { Skeleton } from "@/components/ui/skeleton"
import type { DaySummary } from "@/lib/api-types"
import { formatDayShort, formatDuration, formatSteps, plural, type Units } from "@/lib/format"

import { cn } from "@/lib/utils"

import { WeekLegend } from "./week-view"

/**
 * The strip under the grid: the period's totals in a sentence on the left, how to read the colours on the right.
 * Only days up to today count.
 */
export function PeriodFooter({
  view,
  days,
  today,
  byDay,
  loading,
  units,
}: {
  view: "month" | "week"
  days: string[]
  today: string
  byDay: ReadonlyMap<string, DaySummary>
  loading: boolean
  units: Units
}) {
  const counted = days.filter((d) => d <= today).map((d) => byDay.get(d)).filter((d): d is DaySummary => !!d)
  const steps = counted.reduce((a, d) => a + d.steps, 0)
  const met = counted.filter((d) => d.goalMet).length
  const walked = counted.reduce((a, d) => a + d.walkingSeconds, 0)
  const best = counted.reduce<DaySummary | null>((b, d) => (d.steps > (b?.steps ?? 0) ? d : b), null)
  return (
    <div className="@container/footer flex h-10 shrink-0 items-center gap-4 border-t px-4 text-ui text-muted-foreground select-none">
      <div className="flex min-w-0 flex-1 items-center gap-x-3 truncate tabular-nums" aria-live="polite">
        {loading && counted.length === 0 ? (
          <Skeleton className="h-3.5 w-72" />
        ) : steps === 0 ? (
          <span>No steps {view === "month" ? "this month" : "this week"}</span>
        ) : (
          <>
            <span>
              <span className="font-medium text-foreground">{formatSteps(steps)}</span> steps
            </span>
            <Dot />
            <span>
              goal reached on <span className="text-foreground">{plural(met, "day")}</span>
            </span>
            {walked > 0 && (
              <>
                <Dot className="@max-[46rem]/footer:hidden" />
                <span className="@max-[46rem]/footer:hidden">
                  <span className="text-foreground">{formatDuration(walked)}</span> walked on the treadmill
                </span>
              </>
            )}
            {view === "month" && best && (
              <>
                <Dot className="@max-[58rem]/footer:hidden" />
                <span className="@max-[58rem]/footer:hidden">
                  best {formatDayShort(best.date)}, <span className="text-foreground">{formatSteps(best.steps)}</span>
                </span>
              </>
            )}
          </>
        )}
      </div>
      {view === "month" ? <HeatLegend /> : <WeekLegend units={units} />}
    </div>
  )
}

function Dot({ className }: { className?: string }) {
  return <span aria-hidden className={cn("size-0.5 shrink-0 rounded-full bg-muted-foreground/60", className)} />
}

/** "Less ■■■■■ Goal": the heat edge's five levels, measured against the goal. */
function HeatLegend() {
  return (
    <div className="flex shrink-0 items-center gap-1.5 text-caption" role="img" aria-label="Day colours, from no steps to goal reached">
      Less
      {([0, 1, 2, 3, 4] as HeatLevel[]).map((l) => (
        <span key={l} title={HEAT_LABEL[l]}>
          <HeatSquare level={l} className="size-2.5 rounded-[2px]" />
        </span>
      ))}
      Goal
    </div>
  )
}
