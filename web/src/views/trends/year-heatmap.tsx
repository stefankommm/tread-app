import { useNavigate } from "@tanstack/react-router"
import { useState, type KeyboardEvent } from "react"

import { Skeleton } from "@/components/ui/skeleton"
import { HEAT_BG, HEAT_LABEL, heatLevel } from "@/components/walk/day-heat"
import { HeatSquare } from "@/components/walk/heat-square"
import type { DaySummary, Settings } from "@/lib/api-types"
import { addDaysToKey, parseDayKey } from "@/lib/dates"
import { formatDayFull, formatPercent, formatSteps, formatWeekday } from "@/lib/format"
import { cue } from "@/lib/sound/cues"
import { cn } from "@/lib/utils"

import { ChartCard } from "./chart-card"
import { weekStart } from "./trend-data"

const WEEKS = 53
const monthShort = new Intl.DateTimeFormat("en-US", { month: "short" })

/** The year as week columns of seven days, oldest first; days after today are null. */
function yearColumns(today: string, weekStartsOn: Settings["weekStartsOn"]): (string | null)[][] {
  const first = addDaysToKey(weekStart(today, weekStartsOn), -(WEEKS - 1) * 7)
  return Array.from({ length: WEEKS }, (_, w) =>
    Array.from({ length: 7 }, (_, d) => {
      const key = addDaysToKey(first, w * 7 + d)
      return key <= today ? key : null
    }),
  )
}

/** Where a month's name goes: over the first column that holds the 1st of it, when there is room since the last. */
function monthLabels(columns: (string | null)[][]): { column: number; label: string }[] {
  const out: { column: number; label: string }[] = []
  columns.forEach((days, column) => {
    const first = days.find((d) => d?.endsWith("-01"))
    if (!first) return
    if (out.length && column - out[out.length - 1].column < 3) return
    out.push({ column, label: monthShort.format(parseDayKey(first)) })
  })
  return out
}

function describe(day: DaySummary | undefined, key: string): string {
  if (!day || day.steps === 0) return `${formatDayFull(key)}: no steps`
  return `${formatDayFull(key)}: ${formatSteps(day.steps)} steps, ${day.goalMet ? "goal reached" : `${formatPercent(day.steps / Math.max(1, day.goal))} of the goal`}`
}

/**
 * The last year as a GitHub-style heatmap: one square per day, coloured by how much of that day's goal was walked
 * (not by the busiest day, so a lazy month stays pale). A click, or Enter, opens the day in the Calendar.
 *
 * One tab stop for the whole year: arrow keys move a day (↑ ↓) or a week (← →) and the readout under the grid says
 * the day, so 371 buttons do not each take a Tab press.
 */
export function YearHeatmap({ days, today, weekStartsOn }: { days: DaySummary[] | null; today: string; weekStartsOn: Settings["weekStartsOn"] }) {
  const navigate = useNavigate()
  const [focused, setFocused] = useState(today)
  const [shown, setShown] = useState<string | null>(null)
  const columns = yearColumns(today, weekStartsOn)
  const first = columns[0][0]!
  const byDate = new Map(days?.map((d) => [d.date, d]))
  const active = days?.filter((d) => d.steps > 0).length ?? 0
  const met = days?.filter((d) => d.goalMet).length ?? 0
  // Weekday names for the second, fourth and sixth rows, as GitHub labels them.
  const rowNames = columns[0].map((_, i) => (i % 2 === 1 ? formatWeekday(addDaysToKey(first, i)) : ""))

  const open = (key: string) => {
    cue.toggle(true)
    void navigate({ to: "/calendar", search: { month: key.slice(0, 7), day: key } })
  }

  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    const step = { ArrowUp: -1, ArrowDown: 1, ArrowLeft: -7, ArrowRight: 7 }[event.key]
    if (step === undefined) return
    event.preventDefault()
    let next = addDaysToKey(focused, step)
    if (next > today) next = today
    if (next < first) next = first
    if (next === focused) return cue.bump()
    cue.land({ forward: next > focused, periodChanged: false, goalMet: byDate.get(next)?.goalMet === true })
    setFocused(next)
    setShown(next)
    event.currentTarget.querySelector<HTMLButtonElement>(`[data-day="${next}"]`)?.focus()
  }

  const readout = shown ?? focused

  return (
    <ChartCard
      id="trends-year"
      title="The last year"
      caption={days ? `${active} days with steps, the goal reached on ${met}` : <Skeleton className="mt-1 h-4 w-52" />}
    >
      {/* 4px of room around the squares inside the scroller, so the focus ring of a square at the edge is not cut. */}
      <div className="-mx-1 overflow-x-auto px-1 pt-1 pb-1 [scrollbar-width:thin]">
        <div className="grid min-w-[36rem] grid-cols-[auto_minmax(0,1fr)] gap-x-2">
          <div />
          <div className="relative mb-1.5 h-4 text-caption text-muted-foreground">
            {monthLabels(columns).map((m) => (
              <span key={m.column} className="absolute top-0" style={{ left: `${(m.column / WEEKS) * 100}%` }}>
                {m.label}
              </span>
            ))}
          </div>
          <div className="grid grid-rows-7 gap-[3px] text-micro leading-none text-muted-foreground">
            {rowNames.map((name, i) => (
              <span key={i} className="flex items-center">
                {name}
              </span>
            ))}
          </div>
          <div
            role="group"
            aria-label="Steps by day over the last year. Arrow keys move between days; Enter opens the day in the calendar."
            onKeyDown={onKeyDown}
            onPointerLeave={() => setShown(null)}
            className="grid grid-flow-col grid-cols-[repeat(53,minmax(0,1fr))] grid-rows-7 gap-[3px]"
          >
            {columns.flat().map((key, i) => {
              if (!key) return <span key={`future-${i}`} aria-hidden />
              const day = byDate.get(key)
              const level = days ? heatLevel(day?.steps ?? 0, day?.goal ?? 1) : 0
              return (
                <button
                  key={key}
                  type="button"
                  data-day={key}
                  tabIndex={key === focused ? 0 : -1}
                  aria-label={describe(day, key)}
                  aria-current={key === today ? "date" : undefined}
                  onClick={() => open(key)}
                  onPointerEnter={() => setShown(key)}
                  onFocus={() => setFocused(key)}
                  className={cn(
                    "aspect-square w-full cursor-pointer rounded-[2px] outline-none focus-visible:outline-2 focus-visible:outline-offset-1 focus-visible:outline-ring hover:brightness-95 dark:hover:brightness-125",
                    days ? HEAT_BG[level] : "animate-pulse bg-heat-0 motion-reduce:animate-none",
                    key === today && "ring-[1.5px] ring-foreground/70",
                  )}
                />
              )
            })}
          </div>
        </div>
      </div>
      <div className="mt-3 flex flex-wrap items-center justify-between gap-x-6 gap-y-2 text-ui">
        <p className="min-h-5 text-muted-foreground tabular-nums" aria-live="polite">
          {days ? describe(byDate.get(readout), readout) : ""}
        </p>
        <div className="flex items-center gap-1.5 text-caption text-muted-foreground">
          <span>None</span>
          {([0, 1, 2, 3, 4] as const).map((l) => (
            <span key={l} title={HEAT_LABEL[l]}>
              <HeatSquare level={l} className="size-3 rounded-[2px]" />
            </span>
          ))}
          <span>Goal</span>
        </div>
      </div>
    </ChartCard>
  )
}
