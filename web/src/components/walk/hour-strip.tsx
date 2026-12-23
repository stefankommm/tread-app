import type { HourBucket } from "@/lib/api-types"
import { cn } from "@/lib/utils"

/**
 * The 24 hours of a day as bars: when the walking happened. Bars are scaled to the day's busiest hour.
 *
 *   <HourStrip hours={[0, 0, …24 numbers]} />                        a calendar cell: one colour, 16px
 *   <HourStrip hours={detail.hours} split currentHour={14} labels className="h-24" />   Today's strip
 *
 * `hours` is 24 numbers or the API's HourBucket[]. `split` stacks the treadmill (deep orange) under the phone
 * (light) from each bucket's bySource; it needs HourBucket[]. `currentHour` marks the hour under way and dims the
 * hours still to come. `labels` adds the 0 / 6 / 12 / 18 ruler under the bars. Decorative for screen readers:
 * pass `aria-label` words, or label what is around it.
 */
export function HourStrip({
  hours,
  split = false,
  currentHour,
  labels = false,
  className,
  "aria-label": ariaLabel,
}: {
  hours: number[] | HourBucket[]
  split?: boolean
  currentHour?: number
  labels?: boolean
  className?: string
  "aria-label"?: string
}) {
  const buckets = hours.map((h, hour) => (typeof h === "number" ? { hour, steps: h, bySource: {} } : h))
  const peak = Math.max(1, ...buckets.map((b) => b.steps))
  return (
    <div className={cn("flex h-4 flex-col", className)} role={ariaLabel ? "img" : undefined} aria-label={ariaLabel} aria-hidden={ariaLabel ? undefined : true}>
      <div className="grid min-h-0 flex-1 grid-cols-[repeat(24,minmax(0,1fr))] items-end gap-px">
        {buckets.map((b) => {
          const future = currentHour !== undefined && b.hour > currentHour
          const now = currentHour === b.hour
          if (b.steps <= 0) {
            return <span key={b.hour} className={cn("h-px self-end rounded-full", future ? "bg-foreground/5" : "bg-foreground/12", now && "bg-primary/60")} />
          }
          const height = `${Math.max(8, (b.steps / peak) * 100)}%`
          if (!split) return <span key={b.hour} className="rounded-[1.5px] bg-primary/80" style={{ height }} />
          const tread = Math.min(b.steps, b.bySource.treadmill ?? 0)
          const treadShare = b.steps > 0 ? tread / b.steps : 0
          return (
            <span key={b.hour} className="flex flex-col justify-end overflow-hidden rounded-[2px]" style={{ height }}>
              <span className="min-h-0 flex-1 bg-source-phone" />
              {tread > 0 && <span className="bg-source-treadmill" style={{ height: `${treadShare * 100}%` }} />}
            </span>
          )
        })}
      </div>
      {labels && (
        <div className="mt-1.5 grid grid-cols-[repeat(24,minmax(0,1fr))] text-micro text-muted-foreground tabular-nums">
          {[0, 6, 12, 18].map((h) => (
            <span key={h} className="whitespace-nowrap" style={{ gridColumn: `${h + 1} / span 6` }}>
              {String(h).padStart(2, "0")}:00
            </span>
          ))}
        </div>
      )}
    </div>
  )
}
