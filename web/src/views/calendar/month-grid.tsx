import { Tooltip as TooltipPrimitive } from "@base-ui/react/tooltip"
import type { RefObject } from "react"

import { Skeleton } from "@/components/ui/skeleton"
import { heatLevel, HEAT_BG } from "@/components/walk/day-heat"
import { GoalMark } from "@/components/walk/goal-mark"
import { HourStrip } from "@/components/walk/hour-strip"
import type { DaySummary, HourBucket } from "@/lib/api-types"
import { parseDayKey } from "@/lib/dates"
import { formatCompact, formatDayFull, formatDayShort, formatPercent, formatSteps, formatWeekday } from "@/lib/format"
import { cn } from "@/lib/utils"

import { isoWeek, isWeekend, monthOf } from "./calendar-dates"
import { dayTip } from "./tip-handles"

const NO_HOURS: number[] = Array.from({ length: 24 }, () => 0)

/*
 * The month as a habit grid: six weeks of day cells, each one button showing the date, the goal mark, the steps and
 * when the walking happened, with a heat edge on its floor so the month reads as a heatmap from across the room.
 * A narrow column on the right sums up each week. The grid is one Tab stop (roving tabindex on the cursor day);
 * the arrow keys are handled by the view, which moves the cursor and focuses its cell.
 */
export function MonthGrid({
  gridRef,
  weeks,
  month,
  today,
  byDay,
  hours,
  goal,
  selected,
  cursor,
  loading,
  dimmed,
  onOpen,
}: {
  gridRef: RefObject<HTMLDivElement | null>
  weeks: string[][]
  month: string
  today: string
  byDay: ReadonlyMap<string, DaySummary>
  hours: ReadonlyMap<string, HourBucket[]>
  goal: number
  /** The day open in the day panel. */
  selected: string | null
  /** The keyboard's day: the one Tab lands on. */
  cursor: string
  loading: boolean
  /** The previous month is still on screen while this one loads: dim it and keep it from being clicked. */
  dimmed: boolean
  onOpen: (day: string) => void
}) {
  return (
    <div
      ref={gridRef}
      role="grid"
      aria-label="Days of the month"
      aria-readonly
      aria-busy={loading || dimmed}
      inert={dimmed}
      className={cn("flex min-h-0 flex-1 flex-col transition-opacity duration-150", dimmed && "opacity-45")}
    >
      <div role="row" className="grid h-7 shrink-0 grid-cols-[repeat(7,minmax(0,1fr))_5.5rem] border-b select-none">
        {weeks[0].map((day, i) => (
          <div
            key={day}
            role="columnheader"
            aria-label={parseDayKey(day).toLocaleDateString("en-US", { weekday: "long" })}
            className={cn("flex items-center px-2.5 text-ui text-muted-foreground", i < 6 && "border-r border-border/70")}
          >
            {formatWeekday(day)}
          </div>
        ))}
        <div role="columnheader" className="flex items-center border-l px-2.5 text-ui text-muted-foreground">
          Week
        </div>
      </div>
      <div className="grid min-h-0 flex-1 grid-rows-[repeat(6,minmax(--spacing(22),1fr))] overflow-y-auto overscroll-contain">
        {weeks.map((week, w) => (
          <div key={week[0]} role="row" className={cn("grid grid-cols-[repeat(7,minmax(0,1fr))_5.5rem]", w > 0 && "border-t border-border/70")}>
            {week.map((day, i) => (
              <DayCell
                key={day}
                day={day}
                inMonth={monthOf(day) === month}
                today={today}
                summary={byDay.get(day)}
                hours={hours.get(day)}
                goal={goal}
                selected={selected === day}
                tabStop={cursor === day}
                loading={loading}
                lastInRow={i === 6}
                onOpen={onOpen}
              />
            ))}
            <WeekSummary week={week} today={today} byDay={byDay} loading={loading} />
          </div>
        ))}
      </div>
    </div>
  )
}

/** Weekends get a whisper of cool grey and days of the neighbouring months a little more (VybookujTo's dayShade). */
function shade(day: string, inMonth: boolean): string | undefined {
  if (!inMonth) return "bg-[oklch(0.5_0.02_250/5%)] dark:bg-black/20"
  if (isWeekend(day)) return "bg-[oklch(0.5_0.02_250/2.5%)] dark:bg-white/[0.02]"
  return undefined
}

function DayCell({
  day,
  inMonth,
  today,
  summary,
  hours,
  goal,
  selected,
  tabStop,
  loading,
  lastInRow,
  onOpen,
}: {
  day: string
  inMonth: boolean
  today: string
  summary: DaySummary | undefined
  hours: HourBucket[] | undefined
  goal: number
  selected: boolean
  tabStop: boolean
  loading: boolean
  lastInRow: boolean
  onOpen: (day: string) => void
}) {
  const isToday = day === today
  const future = day > today
  const steps = summary?.steps ?? 0
  const dayGoal = summary?.goal ?? goal
  const firstOfMonth = day.endsWith("-01")
  const date = (
    <span
      className={cn(
        "flex h-6 min-w-6 items-center justify-center rounded-full text-ui font-medium tabular-nums",
        firstOfMonth && !isToday ? "px-0" : "px-1.5",
        // The deeper orange: the light number on the primary orange measured 3.4:1 (2.7:1 in dark), this 4.9:1.
        isToday && "bg-chart-4 px-1.5 text-primary-foreground",
        !isToday && (future || !inMonth) && "text-muted-foreground",
      )}
    >
      {firstOfMonth ? formatDayShort(day) : Number(day.slice(8))}
    </span>
  )
  const cell = cn("relative flex min-w-0", !lastInRow && "border-r border-border/70", shade(day, inMonth))

  if (future) {
    return (
      <div role="gridcell" aria-disabled className={cn(cell, "p-1.5 select-none")}>
        {date}
      </div>
    )
  }

  const level = summary ? heatLevel(steps, dayGoal) : null
  const label = `${formatDayFull(day)}${isToday ? ", today" : ""}: ${
    summary ? (steps > 0 ? `${formatSteps(steps)} steps, ${summary.goalMet ? "goal reached" : `${formatPercent(steps / Math.max(1, dayGoal))} of the goal`}` : "no steps") : "loading"
  }`

  return (
    <div role="gridcell" aria-selected={selected} className={cell}>
      <TooltipPrimitive.Trigger
        handle={dayTip}
        payload={day}
        type="button"
        data-day={day}
        tabIndex={tabStop ? 0 : -1}
        aria-label={label}
        aria-current={isToday ? "date" : undefined}
        onClick={() => onOpen(day)}
        className={cn(
          "group/day @container flex min-w-0 flex-1 flex-col p-1.5 pb-2.5 text-left outline-none focus-ring-inset",
          "transition-[background-color,box-shadow] duration-150 hover:bg-foreground/[0.035]",
          selected && "bg-primary/[0.06] shadow-[inset_0_0_0_1.5px_var(--primary)] hover:bg-primary/[0.08]",
          !inMonth && "[&>*]:opacity-70",
        )}
      >
        <span className="flex items-start justify-between gap-1">
          {date}
          {steps > 0 && <GoalMark ratio={steps / Math.max(1, dayGoal)} className="mt-1 mr-0.5" />}
        </span>
        <span className="mt-auto flex min-h-5 items-end px-0.5">
          {!summary && loading ? (
            <Skeleton className="h-3.5 w-3/5 max-w-14" />
          ) : steps > 0 ? (
            <>
              <span className="text-title leading-none tabular-nums @max-[3.75rem]:hidden">{formatSteps(steps)}</span>
              <span className="hidden text-ui leading-none font-medium tabular-nums @max-[3.75rem]:inline">{formatCompact(steps)}</span>
            </>
          ) : null}
        </span>
        <HourStrip hours={steps > 0 && hours ? hours : NO_HOURS} className={cn("mt-1.5 h-3.5 px-0.5 @max-[3.25rem]:hidden", steps <= 0 && "opacity-60")} />
        {level !== null && (
          <span aria-hidden className={cn("absolute inset-x-0 bottom-0 h-[3px]", HEAT_BG[level], level === 0 && "opacity-70")} />
        )}
      </TooltipPrimitive.Trigger>
    </div>
  )
}

/** The week's column: its number, its steps, and one dot per day (green at goal, orange for some, grey for none). */
function WeekSummary({ week, today, byDay, loading }: { week: string[]; today: string; byDay: ReadonlyMap<string, DaySummary>; loading: boolean }) {
  const elapsed = week.filter((d) => d <= today)
  const total = elapsed.reduce((sum, d) => sum + (byDay.get(d)?.steps ?? 0), 0)
  const met = elapsed.filter((d) => byDay.get(d)?.goalMet).length
  return (
    <div role="gridcell" className="flex min-w-0 flex-col justify-between border-l bg-muted/35 px-2.5 py-2 select-none dark:bg-white/[0.015]">
      <span className="text-micro text-muted-foreground tabular-nums">W{isoWeek(week[3])}</span>
      {elapsed.length > 0 &&
        (loading && total === 0 ? (
          <Skeleton className="h-8 w-full" />
        ) : (
          <div className="grid gap-1.5">
            <p className={cn("text-ui leading-none font-medium tabular-nums", total === 0 && "font-normal text-muted-foreground")} aria-label={`${formatSteps(total)} steps this week`}>
              {total > 0 ? formatCompact(total) : "–"}
            </p>
            <div className="flex gap-[3px]" aria-label={`Goal reached on ${met} of ${elapsed.length} days`} role="img">
              {week.map((d) => {
                const s = byDay.get(d)
                return (
                  <span
                    key={d}
                    className={cn(
                      "size-1.5 rounded-full",
                      d > today ? "bg-foreground/8" : s?.goalMet ? "bg-goal" : s && s.steps > 0 ? "bg-primary/55" : "bg-foreground/15",
                    )}
                  />
                )
              })}
            </div>
          </div>
        ))}
    </div>
  )
}
