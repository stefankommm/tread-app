import type { DaySummary } from "@/lib/api-types"
import { formatPercent, formatSteps } from "@/lib/format"
import { cn } from "@/lib/utils"

import { sourceMeta, sourceSplit } from "./sources"

/**
 * A thin stacked bar of the day's steps by source. Decorative; pair it with SourceLegend for the words.
 *
 *   <SourceBar day={today} className="h-1.5" />
 */
export function SourceBar({ day, className }: { day: Pick<DaySummary, "steps" | "bySource">; className?: string }) {
  const parts = sourceSplit(day)
  return (
    <div aria-hidden className={cn("flex h-1.5 w-full gap-0.5 overflow-hidden rounded-full", parts.length === 0 && "bg-(--track-fill)", className)}>
      {parts.map((p) => (
        <span key={p.source} className={cn("h-full rounded-full", sourceMeta(p.source).fill)} style={{ flexGrow: p.steps, flexBasis: 0, minWidth: 4 }} />
      ))}
    </div>
  )
}

/**
 * The words for SourceBar: a dot, the source's name and its steps (and share) per source.
 *
 *   <SourceLegend day={today} />                 "● Treadmill 4,210  ● Phone 2,202"
 *   <SourceLegend day={today} layout="rows" />   one row each, numbers right-aligned, with the share
 */
export function SourceLegend({
  day,
  layout = "inline",
  className,
}: {
  day: Pick<DaySummary, "steps" | "bySource">
  layout?: "inline" | "rows" | "balanced"
  className?: string
}) {
  const parts = sourceSplit(day)
  if (parts.length === 0) return <p className={cn("text-ui text-muted-foreground", className)}>No steps yet</p>
  if (layout === "rows") {
    return (
      <dl className={cn("grid gap-1.5 text-ui", className)}>
        {parts.map((p) => (
          <div key={p.source} className="flex items-center gap-2">
            <span className={cn("size-2 shrink-0 rounded-full", sourceMeta(p.source).dot)} aria-hidden />
            <dt className="min-w-0 flex-1 truncate text-muted-foreground">{sourceMeta(p.source).label}</dt>
            <dd className="tabular-nums">{formatSteps(p.steps)}</dd>
            <dd className="w-10 text-right text-muted-foreground tabular-nums">{formatPercent(p.steps / Math.max(1, day.steps))}</dd>
          </div>
        ))}
      </dl>
    )
  }
  // Balanced: centred under something, each source in an equal column, the first held to the middle from the left and
  // the last from the right, so a count that grows while walking pushes only its own side outwards.
  const anchor = (i: number) => (layout !== "balanced" || parts.length === 1 ? "" : i === 0 ? "justify-self-end" : i === parts.length - 1 ? "justify-self-start" : "justify-self-center")
  return (
    <ul className={cn(layout === "balanced" ? "grid auto-cols-fr grid-flow-col justify-items-center gap-x-4 text-ui" : "flex flex-wrap items-center gap-x-4 gap-y-1 text-ui", className)}>
      {parts.map((p, i) => (
        <li key={p.source} className={cn("flex items-center gap-1.5", anchor(i))}>
          <span className={cn("size-2 shrink-0 rounded-full", sourceMeta(p.source).dot)} aria-hidden />
          <span className="text-muted-foreground">{sourceMeta(p.source).label}</span>
          <span className="tabular-nums">{formatSteps(p.steps)}</span>
        </li>
      ))}
    </ul>
  )
}
