import { useState } from "react"
import { Bar, BarChart, CartesianGrid, Cell, XAxis, YAxis } from "recharts"

import { ChartContainer, ChartTooltip } from "@/components/ui/chart"
import { Skeleton } from "@/components/ui/skeleton"
import { ToggleGroup, ToggleGroupItem } from "@/components/ui/toggle-group"
import type { PeriodTotal, Stats } from "@/lib/api-types"
import { addDaysToKey, parseDayKey } from "@/lib/dates"
import { formatCompact, formatDayShort, formatDistance, formatSteps, plural, type Units } from "@/lib/format"

import { ChartCard } from "./chart-card"
import { ChartTip } from "./chart-tip"

type Kind = "weeks" | "months"

const monthShort = new Intl.DateTimeFormat("en-US", { month: "short" })
const monthLong = new Intl.DateTimeFormat("en-US", { month: "long", year: "numeric" })

/** Days in the period that starts on `start`, for "4 of 7 days". */
function periodDays(kind: Kind, start: string): number {
  if (kind === "weeks") return 7
  const d = parseDayKey(start)
  return new Date(d.getFullYear(), d.getMonth() + 1, 0).getDate()
}

/**
 * Steps per week or per month (the last twelve of each, from GET /api/stats). The period under way is drawn
 * lighter: it is not over, and a half-finished week next to whole ones would read as a drop.
 */
export function PeriodChart({ stats, units }: { stats: Stats | null; units: Units }) {
  const [kind, setKind] = useState<Kind>("weeks")
  const periods = stats ? (kind === "weeks" ? stats.weeks : stats.months) : null
  const finished = periods?.slice(0, -1) ?? []
  const typical = finished.length ? finished.reduce((a, p) => a + p.steps, 0) / finished.length : 0
  const tick = (start: string) => (kind === "weeks" ? formatDayShort(start) : monthShort.format(parseDayKey(start)))

  return (
    <ChartCard
      id="trends-periods"
      title={kind === "weeks" ? "Weeks" : "Months"}
      caption={periods ? `${formatSteps(typical)} steps in a typical ${kind === "weeks" ? "week" : "month"}` : <Skeleton className="mt-1 h-4 w-44" />}
      action={
        <ToggleGroup variant="segmented" aria-label="Period" value={[kind]} onValueChange={([v]) => v && setKind(v as Kind)}>
          <ToggleGroupItem value="weeks">Weeks</ToggleGroupItem>
          <ToggleGroupItem value="months">Months</ToggleGroupItem>
        </ToggleGroup>
      }
    >
      {periods ? (
        <ChartContainer config={{ steps: { label: "Steps" } }} className="aspect-auto min-h-52 w-full flex-1">
          <BarChart data={periods} margin={{ top: 8, right: 4, bottom: 0, left: 0 }} barCategoryGap="24%" accessibilityLayer>
            <CartesianGrid vertical={false} />
            <XAxis dataKey="start" tickLine={false} axisLine={false} tickMargin={8} minTickGap={12} tickFormatter={tick} />
            <YAxis width={44} tickLine={false} axisLine={false} tickMargin={4} tickFormatter={(v: number) => (v === 0 ? "0" : formatCompact(v))} />
            <ChartTooltip
              cursor={{ fill: "var(--muted)", opacity: 0.7 }}
              isAnimationActive={false}
              content={({ active, payload }) => {
                const p = active ? (payload?.[0]?.payload as PeriodTotal | undefined) : undefined
                if (!p) return null
                const current = p === periods[periods.length - 1]
                const title =
                  kind === "weeks" ? `Week of ${formatDayShort(p.start)} – ${formatDayShort(addDaysToKey(p.start, 6))}` : monthLong.format(parseDayKey(p.start))
                return (
                  <ChartTip
                    title={title}
                    rows={[
                      { key: "steps", label: "Steps", value: formatSteps(p.steps) },
                      { key: "avg", label: "Per active day", value: p.daysActive ? formatSteps(p.steps / p.daysActive) : "–" },
                      { key: "goal", label: "Goal reached", value: `${p.daysGoalMet} of ${plural(periodDays(kind, p.start), "day")}` },
                      { key: "dist", label: "Distance", value: formatDistance(p.distanceKm, units, 1) },
                    ]}
                    note={current ? "So far: this one is not over yet." : undefined}
                  />
                )
              }}
            />
            <Bar dataKey="steps" radius={[3, 3, 0, 0]} maxBarSize={36} isAnimationActive={false}>
              {periods.map((p, i) => (
                <Cell key={p.start} fill="var(--chart-2)" fillOpacity={i === periods.length - 1 ? 0.4 : 1} />
              ))}
            </Bar>
          </BarChart>
        </ChartContainer>
      ) : (
        <Skeleton className="h-52 w-full" />
      )}
    </ChartCard>
  )
}
