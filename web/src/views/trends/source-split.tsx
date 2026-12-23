import { Bar, BarChart, CartesianGrid, XAxis, YAxis } from "recharts"

import { ChartContainer, ChartTooltip } from "@/components/ui/chart"
import { Skeleton } from "@/components/ui/skeleton"
import { SourceBar, SourceLegend } from "@/components/walk/source-bar"
import type { DaySummary, Settings } from "@/lib/api-types"
import { addDaysToKey } from "@/lib/dates"
import { formatCompact, formatDayShort, formatSteps } from "@/lib/format"

import { ChartCard, LegendKey } from "./chart-card"
import { ChartTip } from "./chart-tip"
import { splitByWeek, splitTotal, type SplitWeek } from "./trend-data"

const TREADMILL = "var(--source-treadmill)"
const PHONE = "var(--source-phone)"
const MANUAL = "var(--source-manual)"

/**
 * Treadmill against phone: the last 30 days as one split bar with the numbers, and the last 12 weeks stacked, so a
 * shift from the street to the desk shows. Each day is split after merging, as the day itself counts it.
 */
export function SourceSplit({ days, weekStartsOn }: { days: DaySummary[] | null; weekStartsOn: Settings["weekStartsOn"] }) {
  const month = days ? splitTotal(days.slice(-30)) : null
  const weeks = days ? splitByWeek(days, weekStartsOn, 12) : null
  const hasManual = !!weeks?.some((w) => w.manual > 0)

  return (
    <ChartCard
      id="trends-sources"
      title="Treadmill and phone"
      caption="Where the steps of the last 30 days came from"
      action={
        <div className="hidden items-center gap-3 @md:flex">
          <LegendKey swatch={TREADMILL}>Treadmill</LegendKey>
          <LegendKey swatch={PHONE}>Phone</LegendKey>
          {hasManual && <LegendKey swatch={MANUAL}>By hand</LegendKey>}
        </div>
      }
    >
      {month && weeks ? (
        <>
          <SourceBar day={month} className="h-2" />
          <SourceLegend day={month} layout="rows" className="mt-3" />
          <ChartContainer config={{ treadmill: { label: "Treadmill" }, phone: { label: "Phone" } }} className="mt-5 aspect-auto h-32 w-full">
            <BarChart data={weeks} margin={{ top: 4, right: 4, bottom: 0, left: 0 }} barCategoryGap="24%" accessibilityLayer>
              <CartesianGrid vertical={false} />
              <XAxis dataKey="start" tickLine={false} axisLine={false} tickMargin={8} minTickGap={16} tickFormatter={(s: string) => formatDayShort(s)} />
              <YAxis width={44} tickLine={false} axisLine={false} tickMargin={4} tickCount={3} tickFormatter={(v: number) => (v === 0 ? "0" : formatCompact(v))} />
              <ChartTooltip
                cursor={{ fill: "var(--muted)", opacity: 0.7 }}
                isAnimationActive={false}
                content={({ active, payload }) => {
                  const w = active ? (payload?.[0]?.payload as SplitWeek | undefined) : undefined
                  if (!w) return null
                  return (
                    <ChartTip
                      title={`Week of ${formatDayShort(w.start)} – ${formatDayShort(addDaysToKey(w.start, 6))}`}
                      rows={[
                        { key: "t", label: "Treadmill", value: formatSteps(w.treadmill), swatch: TREADMILL },
                        { key: "p", label: "Phone", value: formatSteps(w.phone), swatch: PHONE },
                        ...(w.manual > 0 ? [{ key: "m", label: "By hand", value: formatSteps(w.manual), swatch: MANUAL }] : []),
                      ]}
                    />
                  )
                }}
              />
              <Bar dataKey="treadmill" stackId="s" fill={TREADMILL} maxBarSize={28} isAnimationActive={false} />
              <Bar dataKey="phone" stackId="s" fill={PHONE} maxBarSize={28} isAnimationActive={false} />
              <Bar dataKey="manual" stackId="s" fill={MANUAL} maxBarSize={28} isAnimationActive={false} />
            </BarChart>
          </ChartContainer>
        </>
      ) : (
        <div className="grid gap-3">
          <Skeleton className="h-2 w-full" />
          <Skeleton className="h-4 w-3/4" />
          <Skeleton className="h-32 w-full" />
        </div>
      )}
    </ChartCard>
  )
}
