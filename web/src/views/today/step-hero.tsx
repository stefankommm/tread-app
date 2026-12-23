import { useQuery } from "@tanstack/react-query"
import { Check, Flame } from "lucide-react"
import { useRef, type ReactNode } from "react"

import { Skeleton } from "@/components/ui/skeleton"
import { AnimatedNumber } from "@/components/walk/animated-number"
import { SourceBar, SourceLegend } from "@/components/walk/source-bar"
import { StepRing } from "@/components/walk/step-ring"
import { useElementWidth } from "@/hooks/use-element-width"
import { useNow } from "@/hooks/use-now"
import { api } from "@/lib/api"
import type { DaySummary, HourBucket } from "@/lib/api-types"
import { addDaysToKey, dayKey } from "@/lib/dates"
import { formatDayLong, formatSteps, plural } from "@/lib/format"
import { qk } from "@/lib/query-keys"
import { cn } from "@/lib/utils"

/**
 * The reason the app exists: today's steps, big, in the goal ring. Under it how today compares with yesterday at the
 * same time, what is left (or that the goal is reached), the streak, and where the steps came from; `footer` under
 * it all (Today's reminder line, whose place is kept). `today` null
 * while the first state is on its way.
 */
export function StepHero({ today, streak, dimmed, footer }: { today: DaySummary | null; streak: number; dimmed: boolean; footer?: ReactNode }) {
  const box = useRef<HTMLDivElement>(null)
  const width = useElementWidth(box)
  // The ring follows the column: 320px where there is room, never under 220.
  const size = Math.round(Math.min(320, Math.max(220, width - 16)))
  const steps = today?.steps ?? 0
  const goal = today?.goal ?? 10_000
  const left = Math.max(0, goal - steps)
  const met = !!today && steps >= goal

  return (
    <section ref={box} aria-label="Steps today" className={cn("flex w-full flex-col items-center transition-opacity duration-300", dimmed && "opacity-55 saturate-50")}>
      <div className="mb-5 h-4 text-ui leading-4 text-muted-foreground">{today ? formatDayLong(today.date) : <Skeleton className="h-4 w-36" />}</div>
      <StepRing value={steps} goal={goal} size={size} stroke={Math.round(size / 16)}>
        {today ? (
          // text-hero is 80px at the full 320px ring; a smaller ring scales the number with it.
          <span className="text-hero" style={{ fontSize: Math.round(size / 4) }}>
            <AnimatedNumber value={steps} fromZero />
          </span>
        ) : (
          <Skeleton className="h-16 w-44 rounded-lg" />
        )}
        <span className="sr-only">steps</span>
        <span className={cn("mt-2 flex items-center gap-1 text-body", met ? "text-goal" : "text-muted-foreground")}>
          {met && <Check className="size-4" strokeWidth={2.5} aria-hidden />}
          {met ? "Goal reached" : `of ${formatSteps(goal)} steps`}
        </span>
      </StepRing>

      {today ? <AgainstYesterday today={today} /> : <p className="mt-3 h-5" />}

      {/* Two sides of a fixed middle: "to go" counts down while walking, and centred as one line, its changing width
          would slide the streak beside it back and forth. */}
      <div className="mt-3 grid w-full grid-cols-[minmax(0,1fr)_auto_minmax(0,1fr)] items-center gap-x-5 text-body">
        <span className="justify-self-end text-right tabular-nums">
          {!today ? (
            <Skeleton className="h-4 w-20" />
          ) : met ? (
            <span className="text-muted-foreground">
              <span className="text-foreground">{formatSteps(steps - goal)}</span> past your goal
            </span>
          ) : (
            <span className="text-muted-foreground">
              <span className="text-foreground">{formatSteps(left)}</span> to go
            </span>
          )}
        </span>
        <span aria-hidden className="size-1 rounded-full bg-border" />
        <span className="flex items-center gap-1.5 justify-self-start text-muted-foreground">
          <Flame className={cn("size-4", streak > 0 ? "text-primary" : "text-muted-foreground/60")} aria-hidden />
          {streak > 0 ? (
            <span>
              <span className="text-foreground tabular-nums">{plural(streak, "day")}</span> in a row
            </span>
          ) : (
            "Reach the goal to start a streak"
          )}
        </span>
      </div>

      {today && today.steps > 0 && (
        <div className="mt-5 w-full max-w-72">
          <SourceBar day={today} />
          <SourceLegend day={today} layout="balanced" className="mt-2.5" />
        </div>
      )}
      {footer && <div className="mt-4 w-full max-w-96">{footer}</div>}
    </section>
  )
}

/**
 * "+1,240 ahead of yesterday at this time": today's steps against yesterday's up to the same minute, worked out from
 * yesterday's hours (whole hours summed, the hour under way pro-rated) and moved on by the minute clock. One quiet
 * line whose room is always kept, so nothing moves when it arrives; empty when yesterday has no steps.
 */
function AgainstYesterday({ today }: { today: DaySummary }) {
  const now = new Date(useNow())
  const yesterday = addDaysToKey(today.date, -1)
  const detail = useQuery({ queryKey: qk.day(yesterday), queryFn: () => api.day(yesterday), staleTime: 5 * 60_000 })
  const hours = detail.data?.hours
  // Just past midnight the live state can still be on the day before: no comparison until the two agree.
  const comparable = !!hours && (detail.data?.summary.steps ?? 0) > 0 && dayKey(now) === today.date
  const diff = comparable ? today.steps - Math.round(stepsBy(hours, now)) : 0
  return (
    <p className="mt-3 h-5 text-ui leading-5 text-muted-foreground tabular-nums">
      {comparable &&
        (diff > 0 ? (
          <>
            <span className="text-foreground">+{formatSteps(diff)}</span> ahead of yesterday at this time
          </>
        ) : diff < 0 ? (
          <>
            <span className="text-foreground">{formatSteps(-diff)}</span> behind yesterday at this time
          </>
        ) : (
          "Level with yesterday at this time"
        ))}
    </p>
  )
}

/** Steps in a day's hours up to the time of day of `at`. */
function stepsBy(hours: HourBucket[], at: Date): number {
  const hour = at.getHours()
  const done = hours.filter((h) => h.hour < hour).reduce((a, h) => a + h.steps, 0)
  const current = hours.find((h) => h.hour === hour)?.steps ?? 0
  return done + (current * at.getMinutes()) / 60
}
