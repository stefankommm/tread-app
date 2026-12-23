import type { CSSProperties, ReactNode } from "react"

import type { BeltState } from "@/lib/api-types"
import { cn } from "@/lib/utils"

/**
 * The belt: a recessed well whose diagonal hatch travels while the belt moves, faster with the speed (one stripe
 * period every 3.6 / speed seconds), and stands still otherwise. Reduced motion: the hatch shows, still.
 *
 *   <BeltWell belt={controls.belt} speedKmh={telemetry.speedKmh}>
 *     <SpeedReadout … /> <SpeedStepper … />
 *   </BeltWell>
 *
 * The children are laid out in a row, spread apart, at the bottom of the 80px well.
 */
export function BeltWell({ belt, speedKmh, children, className }: { belt: BeltState | null; speedKmh: number; children?: ReactNode; className?: string }) {
  const moving = (belt === "running" || belt === "stopping" || belt === "starting") && speedKmh > 0
  return (
    <div
      data-belt={belt ?? "none"}
      className={cn(
        "relative flex min-h-20 items-end justify-between gap-3 overflow-hidden rounded-xl bg-(--track-fill) p-3 text-foreground shadow-track",
        moving && "belt-hatch",
        className,
      )}
      style={{ "--belt-period": `${(3.6 / Math.max(0.5, speedKmh)).toFixed(2)}s` } as CSSProperties}
    >
      {children}
    </div>
  )
}
