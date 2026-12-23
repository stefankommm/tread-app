import { cn } from "@/lib/utils"

import { HEAT_BG, type HeatLevel } from "./day-heat"

/**
 * One day as a heat square (the mini view's week, a year heatmap, a legend). Decorative: label the row around it.
 * `today` rings it in the foreground colour. Size and corners come from `className` (default 14px, 3px corners).
 */
export function HeatSquare({ level, today = false, className }: { level: HeatLevel; today?: boolean; className?: string }) {
  return (
    <span
      aria-hidden
      data-level={level}
      className={cn(
        "block size-3.5 shrink-0 rounded-[3px]",
        HEAT_BG[level],
        today && "ring-[1.5px] ring-foreground ring-offset-[1.5px] ring-offset-transparent",
        className,
      )}
    />
  )
}
