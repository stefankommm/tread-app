import { Tooltip as TooltipPrimitive } from "@base-ui/react/tooltip"
import type { CSSProperties, RefObject } from "react"

import { Skeleton } from "@/components/ui/skeleton"
import { TooltipContent } from "@/components/ui/tooltip"
import { GoalMark } from "@/components/walk/goal-mark"
import { useNow } from "@/hooks/use-now"
import type { DayDetailResponse, DaySummary, SessionSummary } from "@/lib/api-types"
import { applyEventHover } from "@/lib/event-hover"
import { formatDayFull, formatDuration, formatSpeed, formatSteps, formatTime, formatTimeRange, formatWeekday, type Units } from "@/lib/format"
import { cn } from "@/lib/utils"

import { minuteOfDay } from "./calendar-dates"
import { SPEED_BANDS, speedBand } from "./speed-bands"
import { sessionTip } from "./tip-handles"

const HOUR_MARKS = [0, 3, 6, 9, 12, 15, 18, 21]

// Hairlines every hour, a firmer one every six: drawn as two backgrounds so 7 rows need no 168 elements.
const RULER: CSSProperties = {
  backgroundImage:
    "linear-gradient(to right, color-mix(in oklab, var(--border) 100%, transparent) 1px, transparent 1px), linear-gradient(to right, color-mix(in oklab, var(--border) 45%, transparent) 1px, transparent 1px)",
  backgroundSize: "25% 100%, calc(100% / 24) 100%",
}

/*
 * The week as seven rows on a 24-hour ruler (VybookujTo's Gantt, turned to walking): each treadmill walk is a bar
 * placed by its start and end, coloured by its average speed, and the phone's steps off the treadmill are a
 * quieter layer of hourly columns underneath. Today's row carries a now-line. The label column gives each day its
 * steps and goal mark. Clicking a bar opens that day with the walk unfolded; clicking anywhere else in a row opens
 * the day.
 */
export function WeekView({
  gridRef,
  days,
  today,
  byDay,
  details,
  selected,
  cursor,
  openSession,
  units,
  dimmed,
  onOpen,
  onOpenSession,
}: {
  gridRef: RefObject<HTMLDivElement | null>
  days: string[]
  today: string
  byDay: ReadonlyMap<string, DaySummary>
  details: ReadonlyMap<string, DayDetailResponse>
  selected: string | null
  cursor: string
  openSession: number | null
  units: Units
  dimmed: boolean
  onOpen: (day: string) => void
  onOpenSession: (day: string, id: number) => void
}) {
  // One scale for the week's phone layer, so a busy afternoon looks busier than a quiet one on another day.
  const phonePeak = Math.max(1, ...days.flatMap((d) => (details.get(d)?.hours ?? []).map(phoneOnly)))
  return (
    <div ref={gridRef} aria-busy={dimmed} inert={dimmed} className={cn("flex min-h-0 flex-1 flex-col transition-opacity duration-150", dimmed && "opacity-45")}>
      <div aria-hidden className="grid h-7 shrink-0 grid-cols-[8.5rem_minmax(0,1fr)] border-b select-none">
        <span className="border-r border-border/70" />
        <div className="relative mr-4 ml-1">
          {HOUR_MARKS.map((h) => (
            <span
              key={h}
              className="absolute top-1/2 text-micro text-muted-foreground tabular-nums"
              style={{ left: `${(h / 24) * 100}%`, transform: h === 0 ? "translateY(-50%)" : "translate(-50%, -50%)" }}
            >
              {String(h).padStart(2, "0")}:00
            </span>
          ))}
        </div>
      </div>
      <div className="grid min-h-0 flex-1 grid-rows-[repeat(7,minmax(3.75rem,1fr))] scroll-y-stable" role="list" aria-label="Days of the week">
        {days.map((day, i) => (
          <DayRow
            key={day}
            day={day}
            first={i === 0}
            today={today}
            summary={byDay.get(day)}
            detail={details.get(day)}
            selected={selected === day}
            tabStop={cursor === day}
            openSession={openSession}
            phonePeak={phonePeak}
            units={units}
            onOpen={onOpen}
            onOpenSession={onOpenSession}
          />
        ))}
      </div>
      <SessionTip units={units} />
    </div>
  )
}

/** Phone steps in an hour that were not taken on the treadmill. */
function phoneOnly(bucket: { steps: number; bySource: { treadmill?: number } }): number {
  return Math.max(0, bucket.steps - (bucket.bySource.treadmill ?? 0))
}

function DayRow({
  day,
  first,
  today,
  summary,
  detail,
  selected,
  tabStop,
  openSession,
  phonePeak,
  units,
  onOpen,
  onOpenSession,
}: {
  day: string
  first: boolean
  today: string
  summary: DaySummary | undefined
  detail: DayDetailResponse | undefined
  selected: boolean
  tabStop: boolean
  openSession: number | null
  phonePeak: number
  units: Units
  onOpen: (day: string) => void
  onOpenSession: (day: string, id: number) => void
}) {
  const isToday = day === today
  const future = day > today
  const steps = summary?.steps ?? 0
  return (
    <div
      role="listitem"
      className={cn(
        "group/row grid grid-cols-[8.5rem_minmax(0,1fr)] transition-colors",
        !first && "border-t border-border/70",
        selected && "bg-primary/[0.045]",
        future && "bg-[oklch(0.5_0.02_250/3%)] dark:bg-black/15",
      )}
    >
      {future ? (
        <div className="flex flex-col justify-center border-r border-border/70 px-3 text-muted-foreground select-none">
          <DayName day={day} isToday={false} />
        </div>
      ) : (
        <button
          type="button"
          data-day={day}
          tabIndex={tabStop ? 0 : -1}
          aria-pressed={selected}
          aria-current={isToday ? "date" : undefined}
          aria-label={`${formatDayFull(day)}${summary ? `: ${formatSteps(steps)} steps` : ""}`}
          onClick={() => onOpen(day)}
          className={cn(
            "flex min-w-0 flex-col justify-center gap-1 border-r border-border/70 px-3 text-left outline-none focus-ring-inset hover:bg-foreground/[0.03]",
            selected && "shadow-[inset_2px_0_0_var(--primary)]",
          )}
        >
          <DayName day={day} isToday={isToday} />
          {summary ? (
            <span className="flex items-center gap-1.5 text-ui tabular-nums">
              {steps > 0 ? (
                <>
                  <GoalMark ratio={steps / Math.max(1, summary.goal)} className="size-3.5" />
                  {formatSteps(steps)}
                </>
              ) : (
                <span className="text-muted-foreground">No steps</span>
              )}
            </span>
          ) : (
            <Skeleton className="h-3.5 w-16" />
          )}
        </button>
      )}
      {/* The track: clicking empty time opens the day; the bars inside are buttons of their own. */}
      <div
        aria-hidden={future || undefined}
        onClick={future ? undefined : () => onOpen(day)}
        className={cn("relative mr-4 ml-1 min-h-0", !future && "cursor-pointer")}
        style={RULER}
      >
        {detail && (
          <div className="absolute inset-x-0 bottom-1 h-[42%]">
            {detail.hours.map((h) => {
              const phone = phoneOnly(h)
              if (phone <= 0) return null
              return (
                <span
                  key={h.hour}
                  className="absolute bottom-0 rounded-t-[2px] bg-source-phone/45 dark:bg-source-phone/40"
                  style={{ left: `calc(${(h.hour / 24) * 100}% + 1px)`, width: "calc(100% / 24 - 2px)", height: `${Math.max(6, (phone / phonePeak) * 100)}%` }}
                />
              )
            })}
          </div>
        )}
        {detail?.sessions.map((s) => (
          <SessionBar key={s.id} day={day} session={s} open={openSession === s.id} units={units} onOpen={() => onOpenSession(day, s.id)} />
        ))}
        {isToday && <NowLine day={day} />}
      </div>
    </div>
  )
}

function DayName({ day, isToday }: { day: string; isToday: boolean }) {
  return (
    <span className="flex items-center gap-1.5 text-ui">
      <span className={cn("w-7", !isToday && "text-muted-foreground")}>{formatWeekday(day)}</span>
      <span
        className={cn(
          "flex size-6 items-center justify-center rounded-full font-medium tabular-nums",
          // The deeper orange, as the month's today: the light number reads at 4.9:1 on it.
          isToday && "bg-chart-4 text-primary-foreground",
        )}
      >
        {Number(day.slice(8))}
      </span>
    </span>
  )
}

/** One walk on the ruler. A walk still under way runs to now and carries the moving belt's hatch. */
function SessionBar({ day, session, open, units, onOpen }: { day: string; session: SessionSummary; open: boolean; units: Units; onOpen: () => void }) {
  const now = useNow()
  const start = minuteOfDay(session.startedAt, day)
  const end = session.live ? minuteOfDay(new Date(now).toISOString(), day) : minuteOfDay(session.endedAt, day)
  if (end <= start && !session.live) return null
  const band = speedBand(session.avgSpeedKmh)
  return (
    <TooltipPrimitive.Trigger
      handle={sessionTip}
      payload={session}
      type="button"
      data-event-id={`session-${session.id}`}
      aria-label={`Walk ${formatTimeRange(session.startedAt, session.live ? new Date(now) : session.endedAt)}, ${formatSteps(session.steps)} steps at ${formatSpeed(session.avgSpeedKmh, units)}`}
      aria-expanded={open}
      onClick={(event) => {
        event.stopPropagation()
        onOpen()
      }}
      onPointerEnter={() => applyEventHover(document.body, `session-${session.id}`)}
      onPointerLeave={() => applyEventHover(document.body, null)}
      className={cn(
        "absolute top-[16%] h-[38%] min-w-1 rounded-chip text-primary-foreground shadow-[0_0_0_1.5px_var(--background)] outline-none focus-ring",
        "transition-[filter,box-shadow] duration-150 hover:brightness-95 data-[event-hovered]:shadow-[0_0_0_1.5px_var(--background),0_0_0_3px_color-mix(in_oklab,var(--foreground)_35%,transparent)]",
        band.bg,
        open && "shadow-[0_0_0_1.5px_var(--background),0_0_0_3px_var(--primary)]",
        session.live && "belt-hatch [--belt-period:1.6s]",
      )}
      style={{ left: `${(start / 1440) * 100}%`, width: `${(Math.max(end - start, 4) / 1440) * 100}%` }}
    />
  )
}

function SessionTip({ units }: { units: Units }) {
  return (
    <TooltipPrimitive.Root handle={sessionTip} disableHoverablePopup>
      {({ payload: s }) =>
        s ? (
          <TooltipContent side="top" sideOffset={6} className="block px-3 py-2 text-ui">
            <p className="font-medium tabular-nums">
              {formatTime(s.startedAt)}–{s.live ? "now" : formatTime(s.endedAt)}
              <span className="font-normal text-background/65"> · {formatDuration(s.walkingSeconds)} walked</span>
            </p>
            <p className="mt-0.5 text-background/75 tabular-nums">
              {formatSteps(s.steps)} steps · {formatSpeed(s.avgSpeedKmh, units)} average
            </p>
          </TooltipContent>
        ) : null
      }
    </TooltipPrimitive.Root>
  )
}

/** The current minute on today's row, and a soft veil over the hours still to come. */
function NowLine({ day }: { day: string }) {
  const now = useNow()
  const at = (minuteOfDay(new Date(now).toISOString(), day) / 1440) * 100
  return (
    <>
      <span aria-hidden className="pointer-events-none absolute inset-y-0 right-0 bg-[oklch(0.5_0.02_250/3.5%)] dark:bg-black/15" style={{ left: `${at}%` }} />
      <span aria-hidden className="pointer-events-none absolute inset-y-0 w-px bg-primary/70" style={{ left: `${at}%` }}>
        <span className="absolute -top-px -left-[3px] size-[7px] rounded-full bg-primary" />
      </span>
    </>
  )
}

/** The legend for the bars and the phone layer, for the week's footer. */
export function WeekLegend({ units }: { units: Units }) {
  return (
    <div className="flex items-center gap-4 text-caption text-muted-foreground">
      <span className="flex items-center gap-1.5">
        Slower
        <span className="flex gap-0.5" aria-hidden>
          {SPEED_BANDS.map((b) => (
            <span key={b.bg} className={cn("h-2.5 w-3 rounded-[2px]", b.bg)} />
          ))}
        </span>
        Faster
        <span className="sr-only">: walks are coloured by average speed, from under {formatSpeed(SPEED_BANDS[1].from, units)} to over {formatSpeed(SPEED_BANDS[4].from, units)}</span>
      </span>
      <span className="flex items-center gap-1.5">
        <span aria-hidden className="h-2.5 w-2 rounded-t-[2px] bg-source-phone/45 dark:bg-source-phone/40" />
        Phone steps
      </span>
    </div>
  )
}
