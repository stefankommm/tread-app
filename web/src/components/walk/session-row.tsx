import { RowButton } from "@/components/ui/row-button"
import { StateDot } from "@/components/ui/state-dot"
import type { SessionSummary } from "@/lib/api-types"
import { formatDistance, formatDuration, formatSpeed, formatSteps, formatTime, type Units } from "@/lib/format"
import { cn } from "@/lib/utils"

import { ReconnectedNote } from "./reconnected-note"

/**
 * One treadmill walk as a row (VybookujTo's day-sheet anatomy): the start and end time in a tabular column, the
 * source dot, the time walked, and the steps on the right. A walk still being recorded says "now" with a
 * live dot. Distance, average speed and the note go on a second, muted line; "Reconnected 2×" beside the time when
 * the link dropped during the walk.
 *
 *   <SessionRow session={s} units={units} />                         read-only
 *   <SessionRow session={s} units={units} onClick={() => open(s.id)} selected={s.id === openId} />
 *
 * With `onClick` it is a full-bleed RowButton (it bleeds 8px past its column on both sides, for the hover fill).
 */
export function SessionRow({
  session,
  units,
  onClick,
  selected = false,
  className,
}: {
  session: SessionSummary
  units: Units
  onClick?: () => void
  selected?: boolean
  className?: string
}) {
  const body = (
    <>
      <span className="w-24 shrink-0 self-start pt-px text-ui text-muted-foreground tabular-nums">
        {formatTime(session.startedAt)}
        <span className="px-0.5">–</span>
        {session.live ? <span className="text-foreground">now</span> : formatTime(session.endedAt)}
      </span>
      <span className="flex min-w-0 flex-1 flex-col gap-0.5">
        <span className="flex min-w-0 items-center gap-2 text-body whitespace-nowrap">
          {session.live ? <StateDot tone="live" pulse /> : <span aria-hidden className="size-1.5 shrink-0 rounded-full bg-source-treadmill" />}
          <span className="tabular-nums">
            {formatDuration(session.walkingSeconds)}
            <span className="text-muted-foreground"> walked</span>
          </span>
          <ReconnectedNote count={session.interruptions} className="truncate" />
        </span>
        <span className="truncate pl-3.5 text-ui text-muted-foreground tabular-nums">
          {formatDistance(session.distanceKm, units)} · {formatSpeed(session.avgSpeedKmh, units)}
          {session.note && <> · {session.note}</>}
        </span>
      </span>
      <span className="shrink-0 self-start text-right text-body whitespace-nowrap tabular-nums">
        {session.stepsEstimated && <span className="mr-0.5 text-muted-foreground" title="Worked out from distance">≈</span>}
        {formatSteps(session.steps)}
        <span className="ml-1 text-ui text-muted-foreground">steps</span>
      </span>
    </>
  )
  if (onClick) {
    return (
      <RowButton onClick={onClick} aria-pressed={selected} className={cn("gap-3 py-2 aria-pressed:bg-primary/[0.06]", className)}>
        {body}
      </RowButton>
    )
  }
  return <div className={cn("flex items-center gap-3 py-2", className)}>{body}</div>
}
