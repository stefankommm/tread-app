import { Info, TriangleRight } from "lucide-react"
import { useId } from "react"

import { Button } from "@/components/ui/button"
import { Switch } from "@/components/ui/switch"
import { Toggletip } from "@/components/ui/toggletip"
import { useIncline } from "@/hooks/use-device-profile"
import type { InclineInfo } from "@/lib/api-types"
import { cn } from "@/lib/utils"

import { formatIncline, INCLINE_HINT, inclineLabel } from "./incline-words"

/**
 * The manual incline on the Devices page: a switch with its one-line explanation when the user can switch it, what
 * the treadmill does itself when it is motorised, and the way to its profile when it is manual but of a height no one
 * gave. Nothing for a flat treadmill.
 */
export function InclineRow({ deviceId, info, disabled, onEdit }: { deviceId: number; info: InclineInfo; disabled?: boolean; onEdit?: () => void }) {
  const id = useId()
  const incline = useIncline(deviceId, info)
  if (info.adjustment === "none") return null

  if (info.switchable) {
    return (
      <div className="flex items-start justify-between gap-4">
        <div className="min-w-0">
          <label htmlFor={id} className="text-body">
            {inclineLabel(info)}
          </label>
          <p className="text-ui text-pretty text-muted-foreground">{INCLINE_HINT}</p>
        </div>
        <Switch id={id} className="mt-0.5" checked={incline.on} disabled={disabled} onCheckedChange={incline.set} />
      </div>
    )
  }

  return (
    <div className="flex items-start justify-between gap-4">
      <div className="min-w-0">
        <p className="text-body">
          {info.adjustment === "motorised" ? (info.maxPercent ? `Motorised incline, up to ${formatIncline(info.maxPercent)}` : "Motorised incline") : "Incline set by hand"}
        </p>
        <p className="text-ui text-pretty text-muted-foreground">
          {info.adjustment === "motorised"
            ? "The treadmill sets and reports its incline itself."
            : "Its height is not known. Add its highest incline under Edit to switch it here."}
        </p>
      </div>
      {info.adjustment === "manual" && onEdit && (
        <Button variant="outline" size="sm" className="shrink-0" onClick={onEdit} disabled={disabled}>
          Add height
        </Button>
      )}
    </div>
  )
}

/**
 * The incline on Today's treadmill card: one slim row (label, a tip with the explanation, the switch) that is there
 * from the moment the treadmill connects, so flipping it while walking moves nothing. Null when it cannot be switched.
 */
export function InclineToggle({ deviceId, info, disabled }: { deviceId: number; info: InclineInfo; disabled?: boolean }) {
  const id = useId()
  const incline = useIncline(deviceId, info)
  if (!info.switchable) return null
  return (
    <div className="flex h-6 items-center gap-1.5">
      <TriangleRight aria-hidden className={cn("size-3.5 shrink-0 transition-colors", incline.on ? "text-primary" : "text-muted-foreground")} />
      <label htmlFor={id} className={cn("cursor-pointer text-ui transition-colors select-none", incline.on ? "text-foreground" : "text-muted-foreground")}>
        {inclineLabel(info)}
      </label>
      <Toggletip content={INCLINE_HINT} className="max-w-64 text-ui">
        <Button variant="ghost" size="icon-xs" aria-label="About the incline" className="text-muted-foreground">
          <Info aria-hidden />
        </Button>
      </Toggletip>
      <span className="flex-1" />
      <Switch id={id} checked={incline.on} disabled={disabled} onCheckedChange={incline.set} />
    </div>
  )
}

/** The menu bar view's quiet mark while the incline is on: "◺ 3 %". Takes its room whether on or not. */
export function InclineMark({ info, className }: { info: InclineInfo; className?: string }) {
  const on = info.on && info.appliedPercent > 0
  return (
    <span
      aria-label={on ? `${inclineLabel(info)} on` : undefined}
      role={on ? "img" : undefined}
      className={cn("flex items-center justify-end gap-0.5 text-caption text-muted-foreground tabular-nums", !on && "invisible", className)}
    >
      <TriangleRight aria-hidden className="size-3" />
      {formatIncline(info.appliedPercent || info.maxPercent || 0)}
    </span>
  )
}
