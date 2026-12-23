import type { ComponentProps } from "react"
import { AlertTriangle } from "lucide-react"

import { cn } from "@/lib/utils"

/**
 * The tiny square-cornered stamps on event chips, bars and rows: the alert
 * for missing rooms, "Cancelled". Not the <Badge>: these sit inside 20px
 * chips and have to match the chip's own density. A booking's kind is a
 * glyph, not a stamp (KindMark in components/booking-status: the dashed
 * ring, Ban).
 *
 *  - alert:   a red AlertTriangle (10px) on a white stamp, in place of the
 *             children (callers still pass "!"; round 14: a red mark, not
 *             a bold white "!" on red). Name it with role="img" + aria-label.
 *  - outline: muted outlined label (Cancelled), sentence case, regular
 *  - outlineCurrent: outlined in the surrounding chip's ink
 */
const TONES = {
  alert: "inline-flex items-center bg-background py-px text-destructive shadow-xs font-normal",
  outline: "border text-muted-foreground",
  outlineCurrent: "border border-current/30",
} as const

export function ChipBadge({
  tone,
  className,
  children,
  ...props
}: ComponentProps<"span"> & { tone: keyof typeof TONES }) {
  return (
    <span
      className={cn(
        "shrink-0 rounded-sm px-1 text-caption leading-none",
        TONES[tone],
        className
      )}
      {...props}
    >
      {tone === "alert" ? <AlertTriangle className="size-2.5 shrink-0" aria-hidden /> : children}
    </span>
  )
}
