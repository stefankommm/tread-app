import { Dialog as SheetPrimitive } from "@base-ui/react/dialog"
import { useQuery } from "@tanstack/react-query"
import { useNavigate, useSearch } from "@tanstack/react-router"
import { useEffect, useRef, useState } from "react"

import { PageFrame, PageHeader } from "@/components/page-frame"
import { Sheet, SheetContent } from "@/components/ui/sheet"
import { Spinner } from "@/components/ui/spinner"
import { useHotkeys } from "@/hooks/use-hotkeys"
import { useTodayKey } from "@/hooks/use-now"
import { useSettings, useUnits } from "@/hooks/use-settings"
import { api } from "@/lib/api"
import type { CalendarSearch } from "@/app/search"
import { addDaysToKey } from "@/lib/dates"
import { formatMonthYear } from "@/lib/format"
import { isKey, isShortcutBlocked } from "@/lib/hotkeys"
import { useAppState } from "@/lib/live-state"
import { qk } from "@/lib/query-keys"
import { cue } from "@/lib/sound/cues"

import { addMonths, monthOf, monthWeeks, sameDayIn, startOfWeek, weekOf } from "./calendar-dates"
import { PeriodPager, ViewSwitch } from "./calendar-header"
import { DayPanel } from "./day-panel"
import { DayTip } from "./day-tip"
import { EmptyPeriod } from "./empty-period"
import { MonthGrid } from "./month-grid"
import { PeriodFooter } from "./period-footer"
import { useDayDetails, useDaySummaries, usePrefetchRanges } from "./use-calendar-data"
import { useMedia } from "./use-media"
import { weekTitle } from "./week-title"
import { WeekView } from "./week-view"

/** How far back the calendar pages when there is no history yet to say. */
const DEFAULT_BACK_MONTHS = 12

/**
 * Every day of walking: a month of habit cells or a week of walks on a 24-hour ruler, and the day panel for the
 * day picked. The address holds it all (?month=YYYY-MM&day=YYYY-MM-DD&view=week, replaced, not pushed), so a reload
 * or a link lands on the same picture.
 *
 * Two days matter: the open day (`?day=`, shown in the panel and ringed), and the cursor, the day the keyboard is
 * on. They are the same while the panel is open; with it closed the arrows move the cursor and Enter opens it.
 * The week view shows the cursor's week.
 *
 * Keys: ← → ↑ ↓ move the cursor (in Week, ↑ ↓ are days and ← → weeks), [ ] or PageUp / PageDown change the period,
 * T goes to today, M and W switch the view, Enter opens the day, Esc closes the panel.
 */
export function CalendarView() {
  const search = useSearch({ from: "/calendar" })
  const navigate = useNavigate({ from: "/calendar" })
  const today = useTodayKey()
  const settings = useSettings().data
  const units = useUnits()
  const live = useAppState()
  const weekStart = settings?.weekStartsOn ?? "monday"
  const goal = settings?.dailyStepGoal ?? 10_000
  const view = search.view ?? "month"
  const wide = useMedia("(min-width: 1100px)")

  const stats = useQuery({ queryKey: qk.stats, queryFn: api.stats, staleTime: 5 * 60_000 })
  const firstDay = stats.data?.lifetime.firstDay ?? null
  const fallbackFirst = addMonths(monthOf(today), -DEFAULT_BACK_MONTHS)
  const firstMonth = firstDay && monthOf(firstDay) < fallbackFirst ? monthOf(firstDay) : fallbackFirst
  const lastMonth = monthOf(today)
  const clampMonth = (m: string) => (m < firstMonth ? firstMonth : m > lastMonth ? lastMonth : m)
  const clampDay = (d: string) => (d > today ? today : d < `${firstMonth}-01` ? `${firstMonth}-01` : d)

  const openDay = search.day && search.day <= today ? search.day : null
  const month = clampMonth(search.month ?? (openDay ? monthOf(openDay) : lastMonth))
  const weeks = monthWeeks(month, weekStart)
  const gridFirst = weeks[0][0]
  const gridLast = weeks[5][6]

  // The cursor, kept in step with the address: it follows the open day when that changes from outside (a link,
  // the panel's arrows), and in Month it never leaves the six weeks on screen.
  const [cursorState, setCursorState] = useState(() => ({ cursor: openDay ?? (month === lastMonth ? today : `${month}-01`), seen: openDay }))
  let cursor = cursorState.cursor
  if (openDay !== cursorState.seen || (view === "month" && (cursor < gridFirst || cursor > gridLast)) || cursor > today) {
    cursor = openDay && openDay !== cursorState.seen ? openDay : view === "month" ? clampDay(sameDayIn(cursor, month)) : clampDay(cursor)
    setCursorState({ cursor, seen: openDay })
  }
  const setCursor = (next: string) => setCursorState({ cursor: next, seen: openDay })

  const [openSession, setOpenSession] = useState<number | null>(null)

  const go = (patch: Partial<CalendarSearch>) => void navigate({ search: (prev) => ({ ...prev, ...patch }), replace: true })

  // Moving with the keyboard focuses the new cursor cell, so the focus ring is the cursor.
  const gridRef = useRef<HTMLDivElement>(null)
  const focusCursor = useRef(false)
  useEffect(() => {
    if (!focusCursor.current) return
    focusCursor.current = false
    gridRef.current?.querySelector<HTMLElement>(`[data-day="${cursor}"]`)?.focus()
  }, [cursor, view, month])

  const week = weekOf(cursor, weekStart)
  const range = view === "month" ? { from: gridFirst, to: gridLast } : { from: week[0], to: week[6] }
  const data = useDaySummaries(range.from, range.to, today)
  usePrefetchRanges(
    view === "month"
      ? [-1, 1].map((n) => {
          const w = monthWeeks(addMonths(month, n), weekStart)
          return { from: w[0][0], to: w[5][6] }
        })
      : [-7, 7].map((n) => ({ from: addDaysToKey(week[0], n), to: addDaysToKey(week[6], n) })),
    today,
  )
  // Hours for the month's strips (only days that have steps), or the whole week's walks.
  const detailDays =
    view === "month" ? weeks.flat().filter((d) => d <= today && (data.byDay.get(d)?.steps ?? 0) > 0) : week.filter((d) => d <= today)
  const details = useDayDetails(detailDays, { live: live.app?.session ? today : undefined })
  const hours = new Map([...details].map(([d, r]) => [d, r.hours]))

  // ---- moves --------------------------------------------------------------------------------------------------

  /** The period on screen would change to show `day`. */
  const leavesPeriod = (day: string) => (view === "month" ? day < gridFirst || day > gridLast : !week.includes(day))
  const goalMet = (day: string) => data.byDay.get(day)?.goalMet === true

  /** Opens a day in the panel. `byKey`: Enter, which answers even when that day is already open. */
  const open = (day: string, session: number | null = null, byKey = false) => {
    const d = clampDay(day)
    if (byKey) {
      if (d === openDay) cue.bump()
      else cue.toggle(true)
    } else if (!openDay) cue.toggle(true)
    else if (d !== openDay) cue.land({ forward: d > openDay, periodChanged: leavesPeriod(d), goalMet: goalMet(d) })
    setCursor(d)
    setOpenSession(session)
    const inGrid = d >= gridFirst && d <= gridLast
    go({ day: d, month: view === "week" || !inGrid ? monthOf(d) : search.month })
  }
  const close = () => {
    cue.toggle(false)
    go({ day: undefined })
  }

  /** The cursor by `days`; the open day follows it, and the month when it leaves the grid. */
  const moveCursor = (days: number) => {
    const next = clampDay(addDaysToKey(cursor, days))
    if (next === cursor) return cue.bump()
    cue.land({ forward: next > cursor, periodChanged: leavesPeriod(next), goalMet: goalMet(next) })
    focusCursor.current = !openDay || !!gridRef.current?.contains(document.activeElement)
    setCursor(next)
    if (openDay) setOpenSession(null)
    const leaves = view === "week" || next < gridFirst || next > gridLast
    go({ ...(openDay ? { day: next } : {}), ...(leaves ? { month: monthOf(next) } : {}) })
  }

  const canPrev = view === "month" ? month > firstMonth : week[0] > `${firstMonth}-01`
  const canNext = view === "month" ? month < lastMonth : week[6] < today
  const isCurrent = view === "month" ? month === lastMonth : startOfWeek(today, weekStart) === week[0]

  const page = (dir: 1 | -1) => {
    if (dir < 0 ? !canPrev : !canNext) return cue.bump()
    cue.turn(dir > 0)
    if (view === "month") {
      const next = clampMonth(addMonths(month, dir))
      setCursor(clampDay(sameDayIn(cursor, next)))
      go({ month: next })
    } else {
      const next = clampDay(addDaysToKey(cursor, 7 * dir))
      setCursor(next)
      if (openDay) setOpenSession(null)
      go({ month: monthOf(next), ...(openDay ? { day: next } : {}) })
    }
  }
  const goToday = () => {
    cue.home()
    setCursor(today)
    go({ month: undefined, ...(openDay ? { day: today } : {}) })
  }
  const switchView = (next: "month" | "week") => {
    if (next === view) return cue.bump()
    cue.zoom(next)
    go({ view: next === "week" ? "week" : undefined, month: monthOf(cursor) === lastMonth ? undefined : monthOf(cursor) })
  }

  useHotkeys((event) => {
    const target = event.target instanceof Element ? event.target : null
    const inPanel = !!target?.closest("[data-day-panel]")
    const ownsArrows = !!target?.closest("[data-slot=toggle-group], [role=slider], .recharts-wrapper")
    const key = event.key
    const arrows: Record<string, number> =
      view === "month" ? { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -7, ArrowDown: 7 } : { ArrowUp: -1, ArrowDown: 1, ArrowLeft: -7, ArrowRight: 7 }
    if (key in arrows) {
      if (ownsArrows) return
      // In the panel ← → are the panel's own day-before / day-after; ↑ ↓ scroll it.
      if (inPanel && (key === "ArrowUp" || key === "ArrowDown")) return
      event.preventDefault()
      if (inPanel) moveCursor(key === "ArrowLeft" ? -1 : 1)
      else moveCursor(arrows[key])
    } else if (key === "PageUp" || isKey(event, "[", "BracketLeft")) {
      event.preventDefault()
      page(-1)
    } else if (key === "PageDown" || isKey(event, "]", "BracketRight")) {
      event.preventDefault()
      page(1)
    } else if (isKey(event, "t", "KeyT")) {
      // T is "today" everywhere: from another month or week it comes back to this one, and once the calendar
      // already shows today it goes on to the Today view.
      event.preventDefault()
      // T, M, W and Enter act once per press: a held key's auto-repeat would carry T on to the Today view and
      // knock on every repeat of M or W.
      if (event.repeat) return
      if (isCurrent) {
        cue.view(1, 2)
        void navigate({ to: "/" })
      } else goToday()
    } else if (isKey(event, "m", "KeyM")) {
      event.preventDefault()
      if (!event.repeat) switchView("month")
    } else if (isKey(event, "w", "KeyW")) {
      event.preventDefault()
      if (!event.repeat) switchView("week")
    } else if (key === "Enter") {
      // A focused button answers Enter itself.
      if (target?.closest("button, a, [role=button]")) return
      event.preventDefault()
      if (!event.repeat) open(cursor, null, true)
    }
  })

  // Esc closes the panel. Listened for on the way down: a day's tooltip, open while its cell has focus, swallows
  // Escape on the way up, and the panel would then need a second press.
  const escape = useRef<(event: KeyboardEvent) => void>(() => {})
  useEffect(() => {
    escape.current = (event) => {
      if (event.key !== "Escape" || !openDay || !wide || isShortcutBlocked(event)) return
      // Consumed here: the tooltip that may swallow it on the way up would leave it to AppKit, which beeps.
      event.preventDefault()
      close()
      gridRef.current?.querySelector<HTMLElement>(`[data-day="${cursor}"]`)?.focus()
    }
  })
  useEffect(() => {
    const onKey = (event: KeyboardEvent) => escape.current(event)
    window.addEventListener("keydown", onKey, true)
    return () => window.removeEventListener("keydown", onKey, true)
  }, [])

  const title = view === "month" ? formatMonthYear(`${month}-01`) : weekTitle(week)
  const periodDays = view === "month" ? weeks.flat().filter((d) => monthOf(d) === month) : week
  const empty = !data.loading && !data.placeholder && periodDays.filter((d) => d <= today).every((d) => (data.byDay.get(d)?.steps ?? 0) <= 0)

  // The sheet keeps showing the last day while it slides away, instead of emptying first.
  const [shownDay, setShownDay] = useState(openDay)
  if (openDay && openDay !== shownDay) setShownDay(openDay)
  const panelDay = openDay ?? (wide ? null : shownDay)

  const panel = panelDay && (
    <DayPanel
      date={panelDay}
      today={today}
      goal={goal}
      units={units}
      openSession={openSession}
      onOpenSession={setOpenSession}
      onMove={(dir) => {
        setOpenSession(null)
        open(addDaysToKey(panelDay, dir))
      }}
      onClose={close}
      title={wide ? "h2" : SheetPrimitive.Title}
    />
  )

  return (
    <PageFrame
      scroll={false}
      header={
        <PageHeader
          leading={<PeriodPager unit={view} isCurrent={isCurrent} canPrev={canPrev} canNext={canNext} onPrev={() => page(-1)} onToday={goToday} onNext={() => page(1)} />}
          title={<span className="tabular-nums">{title}</span>}
          caption={data.placeholder && <Spinner className="size-3.5 text-muted-foreground" />}
          center={<ViewSwitch view={view} onChange={switchView} />}
        />
      }
    >
      <div className="flex min-h-0 flex-1">
        <div className="relative flex min-w-0 flex-1 flex-col">
          {view === "month" ? (
            <MonthGrid
              gridRef={gridRef}
              weeks={weeks}
              month={month}
              today={today}
              byDay={data.byDay}
              hours={hours}
              goal={goal}
              selected={openDay}
              cursor={cursor}
              loading={data.loading}
              dimmed={data.placeholder}
              onOpen={(d) => open(d)}
            />
          ) : (
            <WeekView
              gridRef={gridRef}
              days={week}
              today={today}
              byDay={data.byDay}
              details={details}
              selected={openDay}
              cursor={cursor}
              openSession={openSession}
              units={units}
              dimmed={data.placeholder}
              onOpen={(d) => open(d)}
              onOpenSession={(d, id) => open(d, id)}
            />
          )}
          {empty && <EmptyPeriod view={view} current={isCurrent} title={title} hasHistory={!!firstDay} onToday={goToday} onAdd={() => open(isCurrent ? today : cursor)} />}
          <PeriodFooter view={view} days={periodDays} today={today} byDay={data.byDay} loading={data.loading} units={units} />
          <DayTip byDay={data.byDay} units={units} />
        </div>
        {wide && panel && (
          <aside aria-label="Day" className="w-80 shrink-0 border-l animate-in duration-200 fade-in-0 slide-in-from-right-3 motion-reduce:animate-none">
            {panel}
          </aside>
        )}
      </div>
      {!wide && (
        <Sheet open={!!openDay} onOpenChange={(o) => !o && close()}>
          <SheetContent
            side="right"
            showCloseButton={false}
            // The panel itself, not its first button: focus on "Day before" would pop its tooltip on every open.
            initialFocus={() => document.querySelector<HTMLElement>("[data-day-panel]")}
            className="w-80 p-0 sm:max-w-80"
          >
            {panel}
          </SheetContent>
        </Sheet>
      )}
    </PageFrame>
  )
}
