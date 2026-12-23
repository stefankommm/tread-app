import { useQuery } from "@tanstack/react-query"
import { useNavigate } from "@tanstack/react-router"
import { CloudOff, TrendingUp } from "lucide-react"

import { PageFrame, PageHeader } from "@/components/page-frame"
import { Button } from "@/components/ui/button"
import { EmptyState } from "@/components/ui/empty-state"
import { useTodayKey } from "@/hooks/use-now"
import { useSettings, useUnits } from "@/hooks/use-settings"
import { api } from "@/lib/api"
import { qk } from "@/lib/query-keys"

import { DailyChart } from "./daily-chart"
import { PeriodChart } from "./period-chart"
import { HourChart, WeekdayChart } from "./rhythm-charts"
import { SourceSplit } from "./source-split"
import { Lifetime, StatTiles } from "./stat-tiles"
import { goalRate, trendRange } from "./trend-data"
import { YearHeatmap } from "./year-heatmap"

/**
 * How the walking changes over weeks and months. Two requests feed the page: GET /api/stats (the numbers the app
 * works out over all history) and one GET /api/days for the last 53 weeks, which the daily chart, the heatmap and
 * the source split share. The shell does not animate this route in: recharts stutters when it mounts mid-slide.
 */
export function TrendsView() {
  const navigate = useNavigate()
  const today = useTodayKey()
  const units = useUnits()
  const settings = useSettings().data
  const weekStartsOn = settings?.weekStartsOn ?? "monday"
  const range = trendRange(today, weekStartsOn)
  const stats = useQuery({ queryKey: qk.stats, queryFn: api.stats })
  const days = useQuery({ queryKey: qk.days(range.from, range.to), queryFn: () => api.days(range.from, range.to), placeholderData: (previous) => previous })

  const history = days.data?.days ?? null
  const s = stats.data ?? null
  const goal = settings?.dailyStepGoal ?? history?.at(-1)?.goal ?? 10_000
  const failed = (stats.isError && !s) || (days.isError && !history)
  const empty = s !== null && s.lifetime.steps === 0

  return (
    <PageFrame
      header={<PageHeader title="Trends" caption={s?.lifetime.firstDay && !empty ? `${s.lifetime.daysActive} days of walking` : undefined} />}
      bodyClassName="@container"
    >
      {failed ? (
        <EmptyState
          size="lg"
          className="h-full"
          icon={<CloudOff />}
          title="Trends could not be loaded"
          description={(stats.error ?? days.error)?.message}
          action={
            <Button variant="outline" onClick={() => void Promise.all([stats.refetch(), days.refetch()])}>
              Try again
            </Button>
          }
        />
      ) : empty ? (
        <EmptyState
          size="lg"
          className="h-full"
          icon={<TrendingUp />}
          title="No trends yet"
          description="Walk on the treadmill or bring in your phone's steps from Apple Health. After a few days you will see how your walking changes here."
          action={
            <>
              <Button onClick={() => void navigate({ to: "/" })}>Go to Today</Button>
              <Button variant="outline" onClick={() => void navigate({ to: "/settings" })}>
                Import from Apple Health
              </Button>
            </>
          }
        />
      ) : (
        <div className="mx-auto flex w-full max-w-6xl flex-col gap-4 px-6 py-6 @3xl:gap-5">
          <StatTiles stats={s} rate={history ? goalRate(history, 30, s?.lifetime.firstDay ?? null) : null} thisYear={today.slice(0, 4)} />
          <DailyChart days={history} goal={goal} />
          <YearHeatmap days={history} today={today} weekStartsOn={weekStartsOn} />
          <div className="grid gap-4 @4xl:grid-cols-2 @3xl:gap-5">
            <PeriodChart stats={s} units={units} />
            <SourceSplit days={history} weekStartsOn={weekStartsOn} />
          </div>
          <div className="grid gap-4 @4xl:grid-cols-2 @3xl:gap-5">
            <HourChart stats={s} />
            <WeekdayChart stats={s} goal={goal} weekStartsOn={weekStartsOn} />
          </div>
          <Lifetime stats={s} units={units} />
        </div>
      )}
    </PageFrame>
  )
}
