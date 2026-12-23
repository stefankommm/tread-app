import { useQuery } from "@tanstack/react-query"
import { ChevronLeft, ChevronRight, Footprints, X } from "lucide-react"
import { useState, type ElementType, type ReactNode } from "react"

import { Button } from "@/components/ui/button"
import { EmptyState } from "@/components/ui/empty-state"
import { SectionTitle } from "@/components/ui/section-label"
import { Skeleton } from "@/components/ui/skeleton"
import { AnimatedNumber } from "@/components/walk/animated-number"
import { GoalMark } from "@/components/walk/goal-mark"
import { SourceBar, SourceLegend } from "@/components/walk/source-bar"
import { StatStrip } from "@/components/walk/stat-strip"
import { beltTimeNote } from "@/components/walk/walk-time"
import { api } from "@/lib/api"
import type { DaySummary } from "@/lib/api-types"
import { distanceParts, durationParts, energyParts, formatDayLong, formatDayFull, formatPercent, formatSteps, plural, type Units } from "@/lib/format"
import { useAppState } from "@/lib/live-state"
import { qk } from "@/lib/query-keys"
import { cn } from "@/lib/utils"

import { ShortcutTip } from "./calendar-header"
import { IntradayChart, PACE_HOURS } from "./intraday-chart"
import { AddSteps, ManualEntries } from "./manual-entries"
import { SessionItem } from "./session-item"

/**
 * One day in full, in the calendar's right-hand panel (a sheet on narrow windows): the steps against the goal and
 * where they came from, distance and time, the day hour by hour, its walks (each unfolds into its minutes, its
 * note and Delete) and the steps added by hand. Today keeps counting from the live state.
 */
export function DayPanel({
  date,
  today,
  goal,
  units,
  openSession,
  onOpenSession,
  onMove,
  onClose,
  title: Title = "h2",
}: {
  date: string
  today: string
  goal: number
  units: Units
  openSession: number | null
  onOpenSession: (id: number | null) => void
  onMove: (days: 1 | -1) => void
  onClose: () => void
  /** The heading element: the sheet passes its own Title so the dialog is named by it. */
  title?: ElementType<{ className?: string; children?: ReactNode }>
}) {
  const live = useAppState().app
  const isToday = date === today
  const walking = isToday && !!live?.session
  const detail = useQuery({
    queryKey: qk.day(date),
    queryFn: () => api.day(date),
    refetchInterval: walking ? 10_000 : 60_000,
  })
  const summary: DaySummary | undefined = isToday && live?.today.date === date ? live.today : detail.data?.summary
  const [adding, setAdding] = useState(false)
  // A different day starts with the form folded (state keyed on the day, not reset by an effect).
  const [addingFor, setAddingFor] = useState(date)
  if (addingFor !== date) {
    setAddingFor(date)
    setAdding(false)
  }

  const sessions = detail.data?.sessions ?? []
  const entries = detail.data?.manualEntries ?? []
  const nothing = !!detail.data && summary !== undefined && summary.steps <= 0 && sessions.length === 0 && entries.length === 0

  return (
    <div data-day-panel tabIndex={-1} className="flex h-full min-h-0 flex-col bg-background outline-none">
      <div className="flex h-12 shrink-0 items-center gap-1 border-b pr-2 pl-4">
        <Title className="min-w-0 flex-1 truncate text-title">
          {isToday ? "Today" : formatDayLong(date)}
          <span className="sr-only">, {formatDayFull(date)}</span>
        </Title>
        <ShortcutTip label="Day before" keys={["←"]}>
          <Button variant="ghost" size="icon-sm" aria-label="Day before" onClick={() => onMove(-1)}>
            <ChevronLeft />
          </Button>
        </ShortcutTip>
        <ShortcutTip label="Day after" keys={["→"]}>
          <Button variant="ghost" size="icon-sm" aria-label="Day after" disabled={isToday} onClick={() => onMove(1)}>
            <ChevronRight />
          </Button>
        </ShortcutTip>
        <ShortcutTip label="Close" keys={["Esc"]}>
          <Button variant="ghost" size="icon-sm" aria-label="Close the day" onClick={onClose}>
            <X />
          </Button>
        </ShortcutTip>
      </div>

      {/* The room for the scroll bar is kept whether or not it shows (scroll-y-stable): opening a section or the Add
          steps form must not make the panel's content jump sideways when the bar appears. And one column that cannot
          outgrow the panel: a chart keeps the width it was drawn at, which would otherwise hold the column wide and
          scroll the panel sideways. */}
      <div key={date} className="min-h-0 flex-1 scroll-y-stable">
        <div className="grid grid-cols-[minmax(0,1fr)] gap-6 px-4 pt-4 pb-8">
          <Headline summary={summary} goal={goal} isToday={isToday} />

          {detail.isError && !detail.data ? (
            <p className="text-ui text-destructive">{detail.error.message}</p>
          ) : nothing ? (
            <EmptyState
              icon={<Footprints />}
              title={isToday ? "No steps yet today" : "Nothing recorded this day"}
              description="Walks on the treadmill appear by themselves, and phone steps once Apple Health is connected. Walked without either? Add the steps by hand."
              action={<AddSteps date={date} open={adding} onOpenChange={setAdding} />}
              className="px-0 py-4"
            />
          ) : (
            <>
              <StatStrip inset="card" items={stats(summary, units)} className="-mt-1" />

              <section aria-labelledby="day-hours" className="grid grid-cols-[minmax(0,1fr)] gap-2">
                <div className="flex items-baseline justify-between gap-2">
                  <SectionTitle id="day-hours" render="h3" className="text-body font-medium">
                    Through the day
                  </SectionTitle>
                  <span className="flex items-center gap-1.5 text-caption text-muted-foreground">
                    <span aria-hidden className="w-3 border-t border-dashed border-muted-foreground" />
                    goal pace
                  </span>
                </div>
                {detail.data ? <IntradayChart hours={detail.data.hours} goal={summary?.goal ?? goal} /> : <Skeleton className="h-32 w-full" />}
                <p className="text-caption text-muted-foreground tabular-nums">
                  The line is {formatSteps((summary?.goal ?? goal) / PACE_HOURS)} steps an hour: the goal spread over {PACE_HOURS} waking hours.
                </p>
              </section>

              <section aria-labelledby="day-walks" className="grid grid-cols-[minmax(0,1fr)] gap-1">
                <SectionTitle id="day-walks" render="h3" className="text-body font-medium" count={sessions.length > 0 ? sessions.length : undefined}>
                  Treadmill walks
                </SectionTitle>
                {!detail.data ? (
                  <div className="grid gap-2 py-2">
                    <Skeleton className="h-9 w-full" />
                    <Skeleton className="h-9 w-full" />
                  </div>
                ) : sessions.length === 0 ? (
                  <p className="py-1 text-ui text-muted-foreground">No walks on the treadmill this day.</p>
                ) : (
                  <div className="grid grid-cols-[minmax(0,1fr)] gap-0.5">
                    {sessions.map((s) => (
                      <SessionItem key={s.id} session={s} units={units} open={openSession === s.id} onOpenChange={(o) => onOpenSession(o ? s.id : null)} />
                    ))}
                  </div>
                )}
              </section>

              <section aria-labelledby="day-manual" className="grid grid-cols-[minmax(0,1fr)] gap-2">
                <SectionTitle id="day-manual" render="h3" className="text-body font-medium" count={entries.length > 0 ? plural(entries.length, "entry", "entries") : undefined}>
                  Added by hand
                </SectionTitle>
                {entries.length > 0 && <ManualEntries entries={entries} />}
                {detail.data && <AddSteps date={date} open={adding} onOpenChange={setAdding} />}
              </section>
            </>
          )}
        </div>
      </div>
    </div>
  )
}

/** The day's steps, big, against its goal, then where they came from. */
function Headline({ summary, goal, isToday }: { summary: DaySummary | undefined; goal: number; isToday: boolean }) {
  if (!summary) {
    return (
      <div className="grid gap-3">
        <Skeleton className="h-8 w-32" />
        <Skeleton className="h-4 w-44" />
        <Skeleton className="h-1.5 w-full" />
      </div>
    )
  }
  const dayGoal = summary.goal || goal
  const ratio = summary.steps / Math.max(1, dayGoal)
  return (
    <div className="grid gap-3">
      <div>
        <p className="flex items-center gap-2.5">
          <AnimatedNumber value={summary.steps} className="text-stat" />
          <GoalMark ratio={ratio} className="size-5" />
        </p>
        <p className={cn("mt-1 text-ui tabular-nums", summary.goalMet ? "text-foreground" : "text-muted-foreground")}>
          {summary.goalMet
            ? `Goal of ${formatSteps(dayGoal)} reached${ratio >= 1.05 ? `, ${formatPercent(ratio)}` : ""}`
            : `${formatPercent(ratio)} of ${formatSteps(dayGoal)} · ${formatSteps(dayGoal - summary.steps)} ${isToday ? "to go" : "short"}`}
        </p>
      </div>
      {summary.steps > 0 && (
        <div className="grid gap-2.5">
          <SourceBar day={summary} />
          <SourceLegend day={summary} layout="rows" />
        </div>
      )}
    </div>
  )
}

function stats(summary: DaySummary | undefined, units: Units) {
  const distance = summary ? distanceParts(summary.distanceKm, units, 1) : undefined
  const walked = summary ? durationParts(summary.walkingSeconds) : undefined
  const energy = summary ? energyParts(summary.energyKcal) : undefined
  return [
    { key: "distance", label: "Distance", value: distance?.value, unit: distance?.unit },
    // Time walked on the treadmill (the day's other figures include the phone's). The belt's own time only when it ran a while with nobody on it. Its line is kept empty otherwise, so the strip
    // does not grow when the note comes (today's numbers change while the panel is open).
    { key: "walked", label: "Walked", value: walked?.value, unit: walked?.unit, hint: (summary && beltTimeNote(summary, { compact: true })) ?? "\u00a0" },
    { key: "energy", label: "Energy", value: energy?.value, unit: energy?.unit },
  ]
}
