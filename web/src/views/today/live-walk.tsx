import { TriangleRight } from "lucide-react"

import { FieldCaption } from "@/components/ui/section-label"
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip"
import { energyNote, INCLINE_HINT, liveInclineLine } from "@/components/walk/incline-words"
import { SpeedTrail } from "@/components/walk/speed-trail"
import type { Capabilities, InclineInfo, LiveSession } from "@/lib/api-types"
import { distanceParts, formatClock, formatSpeed, formatSteps, paceParts, speedParts, type Units } from "@/lib/format"
import { cn } from "@/lib/utils"

/**
 * The walk being recorded: where its steps come from, the time walked, distance, steps, energy (only from a pad that
 * reports it, never "0 kcal") and average pace and speed in a grid, and the speed trail of the last minutes. Every
 * number is tabular and sits in a fixed cell, so nothing moves when they tick. `stale` (the pad stopped answering)
 * dims the numbers: they are the last ones heard, not live.
 *
 * On a treadmill whose incline matters (one the user switches, a motorised one, or a walk with incline in it) one
 * more line, there for the whole walk: the incline it is recorded at and, when Tread's energy (the number shown) is
 * not the treadmill's own, what the treadmill counted.
 */
export function LiveWalk({
  session,
  caps,
  units,
  moving,
  stale,
  incline = null,
}: {
  session: LiveSession
  caps: Capabilities | null
  units: Units
  moving: boolean
  stale: boolean
  incline?: InclineInfo | null
}) {
  const distance = distanceParts(session.distanceKm, units)
  const pace = paceParts(session.avgSpeedKmh, units)
  const speed = speedParts(session.avgSpeedKmh, units)
  const estimated = caps !== null && !caps.reportsSteps
  return (
    <section aria-label="This walk" className="grid gap-3">
      <div className="flex items-baseline justify-between gap-3">
        <h3 className="flex min-w-0 items-baseline gap-1.5 text-ui text-muted-foreground">
          <span className="text-foreground">This walk</span>
          <Tooltip>
            <TooltipTrigger render={<span className="cursor-default truncate text-caption" />}>{estimated ? "estimated from distance" : "counted by the treadmill"}</TooltipTrigger>
            <TooltipContent className="max-w-64 text-ui">
              {estimated
                ? "This treadmill does not count steps, so they are worked out from the distance and your stride length (Settings)."
                : "The treadmill's own step counter counts real footfalls: a belt running with nobody on it adds no steps."}
            </TooltipContent>
          </Tooltip>
        </h3>
        <span className="shrink-0 text-caption text-muted-foreground tabular-nums">top {formatSpeed(session.maxSpeedKmh, units)}</span>
      </div>
      <div className={cn("grid gap-3 transition-opacity duration-300", stale && "opacity-45")}>
        <SpeedTrail values={session.speedTrail} live={moving && !stale} className="h-12" />
        <dl className="grid grid-cols-3 gap-x-3 gap-y-3.5">
          <Cell label="Walked" value={formatClock(session.walkingSeconds)} />
          <Cell label="Distance" value={distance.value} unit={distance.unit} />
          <Cell label="Steps" value={`${estimated ? "≈" : ""}${formatSteps(session.steps)}`} />
          {caps?.reportsEnergy && <Cell label="Energy" value={formatSteps(session.energyKcal)} unit="kcal" />}
          <Cell label="Avg pace" value={pace?.value ?? "–"} unit={pace?.unit} />
          <Cell label="Avg speed" value={session.avgSpeedKmh > 0 ? speed.value : "–"} unit={speed.unit} />
        </dl>
        {((incline && incline.adjustment !== "none") || session.inclinePercent > 0) && (
          <InclineLine session={session} incline={incline} energy={!!caps?.reportsEnergy} />
        )}
      </div>
    </section>
  )
}

function Cell({ label, value, unit }: { label: string; value: string; unit?: string }) {
  return (
    <div className="min-w-0">
      <dt>
        <FieldCaption render="span">{label}</FieldCaption>
      </dt>
      <dd className="mt-0.5 flex items-baseline gap-1 text-heading leading-tight whitespace-nowrap tabular-nums">
        {value}
        {unit && <span className="text-caption font-normal text-muted-foreground">{unit}</span>}
      </dd>
    </div>
  )
}

/** "3 % incline · the treadmill counted 160 kcal": one line, cut short rather than wrapped, the whole of it in the tip. */
function InclineLine({ session, incline, energy }: { session: LiveSession; incline: InclineInfo | null; energy: boolean }) {
  const on = (!!incline?.on && incline.appliedPercent > 0) || session.inclinePercent > 0
  const note = energy ? energyNote(session) : null
  return (
    <Tooltip>
      <TooltipTrigger render={<p className="flex h-4 min-w-0 cursor-default items-center gap-1.5 text-caption text-muted-foreground tabular-nums" />}>
        <TriangleRight aria-hidden className={cn("size-3 shrink-0", on ? "text-primary" : "text-muted-foreground")} />
        <span className="truncate">{liveInclineLine(session, incline, energy)}</span>
      </TooltipTrigger>
      <TooltipContent className="max-w-64 text-ui">{note ?? (incline?.switchable ? INCLINE_HINT : "The incline this walk is recorded at.")}</TooltipContent>
    </Tooltip>
  )
}
