import { Bar, BarChart, ReferenceLine, Tooltip, XAxis, YAxis } from "recharts"

import { ChartContainer, type ChartConfig } from "@/components/ui/chart"
import type { HourBucket } from "@/lib/api-types"
import { formatSteps } from "@/lib/format"

/** The waking hours the goal is spread over to give the "on pace" line: 08:00 to 22:00. */
export const PACE_HOURS = 14

const CONFIG = {
  treadmill: { label: "Treadmill", color: "var(--source-treadmill)" },
  phone: { label: "Phone", color: "var(--source-phone)" },
} satisfies ChartConfig

type Row = { hour: number; treadmill: number; phone: number }

/**
 * The day hour by hour, the treadmill stacked under the phone, with a dashed line at the steps an hour that would
 * reach the goal over the waking day. Hours above the line pulled the day ahead.
 */
export function IntradayChart({ hours, goal }: { hours: HourBucket[]; goal: number }) {
  const rows: Row[] = hours.map((h) => {
    const treadmill = Math.min(h.steps, h.bySource.treadmill ?? 0)
    return { hour: h.hour, treadmill, phone: h.steps - treadmill }
  })
  const pace = goal / PACE_HOURS
  const peak = Math.max(...hours.map((h) => h.steps), pace * 1.2)
  return (
    <ChartContainer config={CONFIG} className="aspect-auto h-32 w-full" role="img" aria-label="Steps per hour, treadmill and phone">
      <BarChart data={rows} margin={{ top: 4, right: 14, bottom: 0, left: 14 }} barCategoryGap={1.5}>
        <XAxis
          dataKey="hour"
          ticks={[0, 6, 12, 18]}
          tickFormatter={(h: number) => `${String(h).padStart(2, "0")}:00`}
          tickLine={false}
          axisLine={false}
          interval={0}
          tickMargin={6}
          className="text-micro tabular-nums"
        />
        <YAxis hide domain={[0, peak]} />
        <Tooltip cursor={{ fill: "var(--muted)", opacity: 0.7 }} isAnimationActive={false} content={<HourTip />} />
        <ReferenceLine y={pace} stroke="var(--muted-foreground)" strokeOpacity={0.6} strokeDasharray="3 3" ifOverflow="extendDomain" />
        <Bar dataKey="treadmill" stackId="s" fill="var(--color-treadmill)" isAnimationActive={false} radius={[0, 0, 1.5, 1.5]} />
        <Bar dataKey="phone" stackId="s" fill="var(--color-phone)" isAnimationActive={false} radius={[2, 2, 0, 0]} />
      </BarChart>
    </ChartContainer>
  )
}

function HourTip({ active, payload }: { active?: boolean; payload?: { payload: Row }[] }) {
  const row = payload?.[0]?.payload
  if (!active || !row) return null
  const h = String(row.hour).padStart(2, "0")
  return (
    <div className="grid min-w-36 gap-1 rounded-lg border border-border/60 bg-popover px-2.5 py-2 text-ui shadow-floating-md">
      <p className="font-medium tabular-nums">
        {h}:00–{h}:59
      </p>
      {row.treadmill + row.phone === 0 ? (
        <p className="text-muted-foreground">No steps</p>
      ) : (
        (["treadmill", "phone"] as const).map((k) =>
          row[k] > 0 ? (
            <p key={k} className="flex items-center gap-2">
              <span aria-hidden className="size-2 rounded-[2px]" style={{ background: CONFIG[k].color }} />
              <span className="flex-1 text-muted-foreground">{CONFIG[k].label}</span>
              <span className="tabular-nums">{formatSteps(row[k])}</span>
            </p>
          ) : null,
        )
      )}
    </div>
  )
}
