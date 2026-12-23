// Ported in part from Siteplane UI (© 2026 Lukas van Uden, Siteplane UI License): see THIRD-PARTY-NOTICES.md.
import type { ReactNode } from "react"
import { Meter as MeterPrimitive } from "@base-ui/react/meter"

import { cn } from "@/lib/utils"

/**
 * A known amount of a whole (a room's share of the bookings, plan usage, how
 * full a day is): Base UI Meter, so screen readers hear the value, with a
 * 6px rounded track in the reports' chart colour.
 *
 *   <Meter value={12} max={40} label={room.name} valueLabel="12 eventov" />
 *
 * `label` names it (muted, left); `valueLabel` is the words on the right
 * (tabular figures). Without a label, give it an `aria-label` (or
 * `aria-labelledby`, the id of words shown beside it). Screen
 * readers hear the share as a percentage in the UI locale.
 */
export function Meter({
  value,
  max = 100,
  label,
  valueLabel,
  className,
  "aria-label": ariaLabel,
  "aria-labelledby": ariaLabelledBy,
}: {
  value: number
  max?: number
  label?: ReactNode
  valueLabel?: ReactNode
  className?: string
  "aria-label"?: string
  "aria-labelledby"?: string
}) {
  return (
    <MeterPrimitive.Root
      value={value}
      max={max}
      locale="en-US"
      aria-label={ariaLabel}
      // Only when given: undefined would replace the id Meter.Label sets.
      {...(ariaLabelledBy ? { "aria-labelledby": ariaLabelledBy } : {})}
      className={cn("grid gap-1", className)}
    >
      {(label || valueLabel) && (
        <div className="flex justify-between gap-3 text-ui">
          {label && <MeterPrimitive.Label className="min-w-0 truncate text-muted-foreground">{label}</MeterPrimitive.Label>}
          {valueLabel && <span className="shrink-0 tabular-nums">{valueLabel}</span>}
        </div>
      )}
      <MeterPrimitive.Track className="h-1.5 overflow-hidden rounded-full bg-muted">
        <MeterPrimitive.Indicator className="rounded-full bg-chart-1 transition-[width] duration-300" />
      </MeterPrimitive.Track>
    </MeterPrimitive.Root>
  )
}
