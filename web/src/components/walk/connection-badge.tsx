import { StateDot } from "@/components/ui/state-dot"
import type { Units } from "@/lib/format"
import type { LiveState } from "@/lib/live-state"
import { cn } from "@/lib/utils"

import { describeConnection } from "./connection"

/**
 * The connection in one line: a state dot, the device (or state) and what the belt is doing, muted.
 *
 *   <ConnectionBadge live={useAppState()} units={units} />            "● CyberPad · Walking · 3.2 km/h"
 *   <ConnectionBadge live={live} units={units} layout="stacked" />    name over detail (the sidebar row)
 */
export function ConnectionBadge({
  live,
  units,
  layout = "inline",
  className,
}: {
  live: LiveState
  units: Units
  layout?: "inline" | "stacked"
  className?: string
}) {
  const words = describeConnection(live, units)
  if (layout === "stacked") {
    return (
      <span className={cn("flex min-w-0 items-center gap-2.5", className)}>
        <StateDot tone={words.tone} pulse={words.pulse} className="ml-0.5" />
        <span className="flex min-w-0 flex-col">
          <span className="truncate text-body leading-tight">{words.title}</span>
          {words.detail && <span className="truncate text-ui leading-tight text-muted-foreground tabular-nums">{words.detail}</span>}
        </span>
      </span>
    )
  }
  return (
    <span role="status" className={cn("flex min-w-0 items-center gap-2 text-ui", className)}>
      <StateDot tone={words.tone} pulse={words.pulse} />
      {/* A long pad name gives way, never what the belt is doing: the name truncates, the state does not. */}
      <span className="truncate">{words.title}</span>
      {words.detail && <span className="-ml-1 shrink-0 whitespace-nowrap text-muted-foreground tabular-nums">· {words.detail}</span>}
    </span>
  )
}
