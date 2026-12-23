import { Bar, BarChart, CartesianGrid, Cell, ReferenceLine, XAxis, YAxis } from "recharts"

import { ChartContainer, ChartTooltip } from "@/components/ui/chart"
import { Skeleton } from "@/components/ui/skeleton"
import type { Settings, Stats } from "@/lib/api-types"
import { formatCompact, formatSteps } from "@/lib/format"

import { ChartCard } from "./chart-card"
import { ChartTip } from "./chart-tip"
import { niceTicks, peakIndex } from "./trend-data"

const PEAK = "var(--chart-3)"
const REST = "var(--chart-1)"

const hh = (hour: number) => `${String(hour).padStart(2, "0")}:00`

/**
 * "When you walk": average treadmill steps for each hour of the day over the last 30 days, the busiest hour in the
 * deep orange. Phone steps are left out on purpose (the API's hourAvgSteps): this is about the desk habit.
 */
export function HourChart({ stats }: { stats: Stats | null }) {
  const data = stats?.hourAvgSteps.map((steps, hour) => ({ hour, steps }))
  const peak = stats ? peakIndex(stats.hourAvgSteps) : -1

  return (
    <ChartCard
      id="trends-hours"
      title="When you walk"
      caption={!stats ? <Skeleton className="mt-1 h-4 w-48" /> : peak < 0 ? "No treadmill walks in the last 30 days" : `Most often between ${hh(peak)} and ${hh((peak + 1) % 24)}`}
    >
      {data ? (
        <ChartContainer config={{ steps: { label: "Steps" } }} className="aspect-auto h-44 w-full">
          <BarChart data={data} margin={{ top: 4, right: 4, bottom: 0, left: 0 }} barCategoryGap="18%" accessibilityLayer>
            <CartesianGrid vertical={false} />
            <XAxis dataKey="hour" tickLine={false} axisLine={false} tickMargin={8} ticks={[0, 6, 12, 18]} interval={0} tickFormatter={hh} />
            <YAxis width={44} tickLine={false} axisLine={false} tickMargin={4} tickFormatter={(v: number) => (v === 0 ? "0" : formatCompact(v))} />
            <ChartTooltip
              cursor={{ fill: "var(--muted)", opacity: 0.7 }}
              isAnimationActive={false}
              content={({ active, payload }) => {
                const p = active ? (payload?.[0]?.payload as { hour: number; steps: number } | undefined) : undefined
                if (!p) return null
                return <ChartTip title={`${hh(p.hour)} – ${hh((p.hour + 1) % 24)}`} rows={[{ key: "s", label: "Average steps", value: formatSteps(p.steps) }]} note="Treadmill, last 30 days" />
              }}
            />
            <Bar dataKey="steps" radius={[2, 2, 0, 0]} isAnimationActive={false}>
              {data.map((d) => (
                <Cell key={d.hour} fill={d.hour === peak ? PEAK : REST} />
              ))}
            </Bar>
          </BarChart>
        </ChartContainer>
      ) : (
        <Skeleton className="h-44 w-full" />
      )}
    </ChartCard>
  )
}

const WEEKDAYS = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"]

/**
 * Average steps for each weekday over the last 12 weeks, in the order the week starts, against the goal line:
 * which days usually make it.
 */
export function WeekdayChart({ stats, goal, weekStartsOn }: { stats: Stats | null; goal: number; weekStartsOn: Settings["weekStartsOn"] }) {
  // The API counts from Monday; a Sunday-first week moves Sunday to the front.
  const order = weekStartsOn === "sunday" ? [6, 0, 1, 2, 3, 4, 5] : [0, 1, 2, 3, 4, 5, 6]
  const data = stats ? order.map((i) => ({ day: WEEKDAYS[i], steps: stats.weekdayAvgSteps[i] })) : null
  const best = data ? peakIndex(data.map((d) => d.steps)) : -1
  const ticks = niceTicks(data ? Math.max(goal * 1.1, ...data.map((d) => d.steps)) : goal)

  return (
    <ChartCard
      id="trends-weekdays"
      title="Weekdays"
      caption={!data ? <Skeleton className="mt-1 h-4 w-40" /> : best < 0 ? "Nothing in the last 12 weeks" : `${data[best].day}s are your strongest`}
    >
      {data ? (
        <ChartContainer config={{ steps: { label: "Steps" } }} className="aspect-auto h-44 w-full">
          <BarChart data={data} margin={{ top: 4, right: 4, bottom: 0, left: 0 }} barCategoryGap="28%" accessibilityLayer>
            <CartesianGrid vertical={false} />
            <XAxis dataKey="day" tickLine={false} axisLine={false} tickMargin={8} interval={0} tickFormatter={(d: string) => d.slice(0, 3)} />
            <YAxis width={44} tickLine={false} axisLine={false} tickMargin={4} ticks={ticks} domain={[0, ticks[ticks.length - 1]]} tickFormatter={(v: number) => (v === 0 ? "0" : formatCompact(v))} />
            <ChartTooltip
              cursor={{ fill: "var(--muted)", opacity: 0.7 }}
              isAnimationActive={false}
              content={({ active, payload }) => {
                const p = active ? (payload?.[0]?.payload as { day: string; steps: number } | undefined) : undefined
                if (!p) return null
                return <ChartTip title={`${p.day}s`} rows={[{ key: "s", label: "Average steps", value: formatSteps(p.steps) }]} note="Last 12 weeks" />
              }}
            />
            <ReferenceLine y={goal} stroke="var(--muted-foreground)" strokeOpacity={0.6} strokeDasharray="4 4" ifOverflow="extendDomain" />
            <Bar dataKey="steps" radius={[3, 3, 0, 0]} maxBarSize={40} isAnimationActive={false}>
              {data.map((d) => (
                <Cell key={d.day} fill={d.steps >= goal ? PEAK : REST} />
              ))}
            </Bar>
          </BarChart>
        </ChartContainer>
      ) : (
        <Skeleton className="h-44 w-full" />
      )}
    </ChartCard>
  )
}
