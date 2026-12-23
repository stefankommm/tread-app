import { useState } from "react"
import { Bar, CartesianGrid, Cell, ComposedChart, Line, ReferenceLine, XAxis, YAxis } from "recharts"

import { ChartContainer, ChartTooltip } from "@/components/ui/chart"
import { Skeleton } from "@/components/ui/skeleton"
import { ToggleGroup, ToggleGroupItem } from "@/components/ui/toggle-group"
import type { DaySummary } from "@/lib/api-types"
import { formatCompact, formatDayFull, formatDayShort, formatPercent, formatSteps } from "@/lib/format"

import { ChartCard, LegendKey } from "./chart-card"
import { ChartTip } from "./chart-tip"
import { dailyPoints, niceTicks, type DailyPoint } from "./trend-data"

const RANGES = { "30": 30, "90": 90 } as const
type Range = keyof typeof RANGES

// Green means the goal everywhere: the year below, the calendar's edges, the mini squares.
const MET = "var(--goal)"
const UNDER = "var(--chart-1)"
const AVERAGE = "var(--foreground)"

/**
 * Steps per day for the last 30 or 90 days: a bar per day (deep orange where the goal was met), the goal as a
 * dashed line, and the 7-day rolling average as a quiet line over the bars, so a single lazy day does not read as
 * a trend. `days` null while loading.
 */
export function DailyChart({ days, goal }: { days: DaySummary[] | null; goal: number }) {
  const [range, setRange] = useState<Range>("30")
  const points = days ? dailyPoints(days, RANGES[range]) : null
  const average = points ? points.reduce((a, p) => a + p.steps, 0) / points.length : 0
  const ticks = niceTicks(points ? Math.max(goal * 1.1, ...points.map((p) => p.steps)) : goal)

  return (
    <ChartCard
      id="trends-daily"
      title="Steps per day"
      caption={points ? `${formatSteps(average)} a day on average over the last ${RANGES[range]} days` : <Skeleton className="mt-1 h-4 w-56" />}
      action={
        <>
          <div className="hidden items-center gap-3 @2xl:flex">
            <LegendKey swatch={MET}>Goal reached</LegendKey>
            <LegendKey swatch={UNDER}>Under goal</LegendKey>
            <LegendKey swatch={AVERAGE} line>
              7-day average
            </LegendKey>
          </div>
          <ToggleGroup variant="segmented" aria-label="Days shown" value={[range]} onValueChange={([v]) => v && setRange(v as Range)}>
            <ToggleGroupItem value="30">30 days</ToggleGroupItem>
            <ToggleGroupItem value="90">90 days</ToggleGroupItem>
          </ToggleGroup>
        </>
      }
    >
      {points ? (
        <ChartContainer config={{ steps: { label: "Steps" } }} className="aspect-auto h-64 w-full">
          <ComposedChart data={points} margin={{ top: 8, right: 52, bottom: 0, left: 0 }} barCategoryGap={range === "30" ? "22%" : "14%"} accessibilityLayer>
            <CartesianGrid vertical={false} strokeDasharray="0" />
            <XAxis
              dataKey="date"
              tickLine={false}
              axisLine={false}
              tickMargin={8}
              minTickGap={28}
              interval="preserveStartEnd"
              tickFormatter={(d: string) => formatDayShort(d)}
            />
            <YAxis width={44} tickLine={false} axisLine={false} tickMargin={4} ticks={ticks} domain={[0, ticks[ticks.length - 1]]} tickFormatter={(v: number) => (v === 0 ? "0" : formatCompact(v))} />
            <ChartTooltip
              cursor={{ fill: "var(--muted)", opacity: 0.7 }}
              isAnimationActive={false}
              content={({ active, payload }) => {
                const p = active ? (payload?.[0]?.payload as DailyPoint | undefined) : undefined
                if (!p) return null
                return (
                  <ChartTip
                    title={formatDayFull(p.date)}
                    rows={[
                      { key: "steps", label: "Steps", value: formatSteps(p.steps), swatch: p.met ? MET : UNDER },
                      { key: "avg", label: "7-day average", value: formatSteps(p.avg) },
                      { key: "goal", label: "Of the goal", value: formatPercent(p.steps / Math.max(1, p.goal)) },
                    ]}
                  />
                )
              }}
            />
            <ReferenceLine
              y={goal}
              stroke="var(--muted-foreground)"
              strokeOpacity={0.6}
              strokeDasharray="4 4"
              ifOverflow="extendDomain"
              label={{ value: `Goal ${formatCompact(goal)}`, position: "right", fill: "var(--muted-foreground)", fontSize: 11 }}
            />
            <Bar dataKey="steps" radius={[3, 3, 0, 0]} maxBarSize={22} isAnimationActive={false}>
              {points.map((p) => (
                <Cell key={p.date} fill={p.met ? MET : UNDER} />
              ))}
            </Bar>
            <Line dataKey="avg" type="monotone" stroke={AVERAGE} strokeOpacity={0.55} strokeWidth={1.5} dot={false} activeDot={false} isAnimationActive={false} />
          </ComposedChart>
        </ChartContainer>
      ) : (
        <Skeleton className="h-64 w-full" />
      )}
    </ChartCard>
  )
}
