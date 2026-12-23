import type { ReactNode } from "react"

import { FieldCaption } from "@/components/ui/section-label"
import { Skeleton } from "@/components/ui/skeleton"
import { cn } from "@/lib/utils"

export type StatItem = {
  key: string
  label: ReactNode
  /** The number, already formatted. Undefined while loading: a skeleton, never a dash (a dash reads as "none"). */
  value: ReactNode | undefined
  /** A small muted unit after the number ("km", "min"). */
  unit?: ReactNode
  /** A muted line under the label. */
  hint?: ReactNode
  accent?: boolean
}

/** One number over its caption, with an optional unit and hint. */
export function Stat({ label, value, unit, hint, accent, size = "heading" }: Omit<StatItem, "key"> & { size?: "heading" | "display" }) {
  return (
    <div className="min-w-0">
      {value === undefined ? (
        <Skeleton className={size === "display" ? "h-7 w-12" : "h-5 w-10"} />
      ) : (
        // The unit drops under a number too wide to leave it room (a 4-digit kcal in the day panel beside a classic
        // scroll bar), rather than sticking out of its cell.
        <p className={cn("flex flex-wrap items-baseline gap-x-1 gap-y-0.5 leading-none whitespace-nowrap tabular-nums", size === "display" ? "text-display" : "text-heading", accent && "text-primary")}>
          {value}
          {unit && <span className="text-ui font-normal text-muted-foreground">{unit}</span>}
        </p>
      )}
      <FieldCaption className="mt-1.5 truncate">{label}</FieldCaption>
      {hint && <p className="mt-0.5 text-caption text-muted-foreground">{hint}</p>}
    </div>
  )
}

/**
 * A row of numbers sharing the width, divided by hairlines (VybookujTo's StatStrip).
 *
 *   <StatStrip inset="card" items={[{ key: "d", label: "Distance", value: "4.62", unit: "km" }, …]} />
 *
 *   inset="card"   a bordered card of its own (default)
 *   inset="plain"  no frame: inside a card that already has one
 * `size="display"` uses the 24px number (a day panel's headline stats).
 */
export function StatStrip({
  items,
  inset = "card",
  size = "heading",
  className,
}: {
  items: StatItem[]
  inset?: "card" | "plain"
  size?: "heading" | "display"
  className?: string
}) {
  return (
    <div className={cn("flex", inset === "card" && "rounded-xl border bg-card", className)}>
      {items.map((item, i) => (
        <div
          key={item.key}
          className={cn("min-w-0 flex-1 py-3", i === 0 ? (inset === "card" ? "pl-4" : "pl-0") : "border-l border-border/70 pl-3.5", i === items.length - 1 && "pr-3")}
        >
          <Stat label={item.label} value={item.value} unit={item.unit} hint={item.hint} accent={item.accent} size={size} />
        </div>
      ))}
    </div>
  )
}
