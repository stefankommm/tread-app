import { Minus, Plus } from "lucide-react"

import { Button } from "@/components/ui/button"
import { Slider } from "@/components/ui/slider"
import { ToggleGroup, ToggleGroupItem } from "@/components/ui/toggle-group"
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip"
import { Kbd } from "@/components/ui/kbd"
import type { Capabilities } from "@/lib/api-types"
import { formatSpeedValue, speedParts, type Units } from "@/lib/format"
import { cn } from "@/lib/utils"
import type { BeltControls } from "@/hooks/use-belt"

import { BeltWell } from "./belt-well"
import { presetSpeeds } from "./speed"

/**
 * The speed as a big number with its unit and a caption above ("Belt speed", "Starts at"). `kmh` null shows a
 * dash. `pending` (a change on its way to the belt) softens the number until the treadmill reports it; `stale` (the
 * pad stopped answering) dims it further, as the last speed heard.
 */
export function SpeedReadout({
  kmh,
  units,
  caption,
  pending = false,
  stale = false,
  size = "stat",
  className,
}: {
  kmh: number | null
  units: Units
  caption?: string
  pending?: boolean
  stale?: boolean
  size?: "stat" | "display"
  className?: string
}) {
  const parts = kmh === null ? null : speedParts(kmh, units)
  return (
    <div className={cn("min-w-0", className)}>
      {caption && <p className="mb-1 text-caption text-muted-foreground">{caption}</p>}
      <p aria-live="polite" className={cn("flex items-baseline gap-1 leading-none tabular-nums transition-opacity duration-200", size === "stat" ? "text-stat" : "text-display", pending && "opacity-60", stale && "opacity-45")}>
        {parts ? parts.value : "–"}
        <span className="text-body font-normal tracking-normal text-muted-foreground">{parts ? parts.unit : speedParts(0, units).unit}</span>
      </p>
    </div>
  )
}

/**
 * − and + by one device step. The buttons sit on the belt's hatch, so they carry their own background.
 * `keys` shows ↓ / ↑ in the tooltips, where those keys work (Today). `hint`, with `disabled`, is why the speed cannot
 * change now ("Start the belt to change the speed"): the pair dims, leaves the Tab order, and says so on hover.
 */
export function SpeedStepper({
  onNudge,
  disabled = false,
  atMin = false,
  atMax = false,
  keys = false,
  hint = null,
  size = "icon-lg",
}: {
  onNudge: (direction: 1 | -1) => void
  disabled?: boolean
  atMin?: boolean
  atMax?: boolean
  keys?: boolean
  hint?: string | null
  size?: "icon" | "icon-lg"
}) {
  const plain = (direction: 1 | -1) => (
    <Button variant="outline" size={size} aria-label={direction === 1 ? "Faster" : "Slower"} disabled className="bg-background shadow-xs hover:bg-background dark:bg-card dark:hover:bg-muted">
      {direction === 1 ? <Plus /> : <Minus />}
    </Button>
  )
  const button = (direction: 1 | -1) => (
    <Tooltip>
      <TooltipTrigger
        render={
          <Button
            variant="outline"
            size={size}
            aria-label={direction === 1 ? "Faster" : "Slower"}
            disabled={disabled || (direction === 1 ? atMax : atMin)}
            onClick={() => onNudge(direction)}
            className="bg-background shadow-xs hover:bg-background dark:bg-card dark:hover:bg-muted"
          />
        }
      >
        {direction === 1 ? <Plus /> : <Minus />}
      </TooltipTrigger>
      <TooltipContent>
        {direction === 1 ? "Faster" : "Slower"}
        {keys && <Kbd>{direction === 1 ? "↑" : "↓"}</Kbd>}
      </TooltipContent>
    </Tooltip>
  )
  const reason = disabled ? hint : null
  if (reason) {
    // A disabled button takes no pointer events: the pair's own box carries the tip, so it shows on hover over
    // either. Same box, same size: nothing moves when the belt pauses.
    return (
      <Tooltip>
        <TooltipTrigger render={<div className="flex shrink-0 gap-1.5" data-no-drag data-speed-hint="" />}>
          {plain(-1)}
          {plain(1)}
        </TooltipTrigger>
        <TooltipContent>{reason}</TooltipContent>
      </Tooltip>
    )
  }
  return (
    <div className="flex shrink-0 gap-1.5" data-no-drag>
      {button(-1)}
      {button(1)}
    </div>
  )
}

/**
 * A slider over the device's range in its own steps, with whole-number ticks under it. While it is dragged only
 * `onChange(kmh, false)` fires (move the readout); on release `onChange(kmh, true)` (send it).
 */
export function SpeedSlider({
  value,
  caps,
  units,
  disabled = false,
  onChange,
  className,
}: {
  value: number | null
  caps: Pick<Capabilities, "minSpeedKmh" | "maxSpeedKmh" | "speedStepKmh">
  units: Units
  disabled?: boolean
  onChange: (kmh: number, commit: boolean) => void
  className?: string
}) {
  const ticks: number[] = []
  for (let v = Math.ceil(caps.minSpeedKmh); v <= Math.floor(caps.maxSpeedKmh); v++) ticks.push(v)
  const span = caps.maxSpeedKmh - caps.minSpeedKmh || 1
  return (
    <div className={cn("grid gap-2", className)}>
      <Slider
        aria-label="Speed"
        value={[value ?? caps.minSpeedKmh]}
        min={caps.minSpeedKmh}
        max={caps.maxSpeedKmh}
        step={caps.speedStepKmh}
        disabled={disabled}
        // Arrow keys change and commit at once: only the commit speaks, as the full speed note (a drag's quieter
        // notes are for a pointer moving).
        onValueChange={(v, details) => details.reason !== "keyboard" && onChange(Array.isArray(v) ? v[0] : v, false)}
        onValueCommitted={(v) => onChange(Array.isArray(v) ? v[0] : v, true)}
        getAriaValueText={(_text, v) => `${formatSpeedValue(v, units)} ${speedParts(v, units).unit}`}
      />
      <div aria-hidden className="relative h-3.5 text-micro text-muted-foreground tabular-nums">
        {ticks.map((t) => (
          <span key={t} className="absolute -translate-x-1/2" style={{ left: `calc(8px + (100% - 16px) * ${(t - caps.minSpeedKmh) / span})` }}>
            {units === "imperial" ? formatSpeedValue(t, units) : t}
          </span>
        ))}
      </div>
    </div>
  )
}

/** Speeds one click away, as a segmented track. The one matching the current speed is pressed. */
export function SpeedPresets({
  value,
  presets,
  units,
  disabled = false,
  onPick,
  className,
}: {
  value: number | null
  presets: number[]
  units: Units
  disabled?: boolean
  onPick: (kmh: number) => void
  className?: string
}) {
  const pressed = presets.find((p) => value !== null && Math.abs(p - value) < 0.05)
  return (
    <ToggleGroup
      variant="segmented"
      aria-label="Speed presets"
      value={pressed === undefined ? [] : [String(pressed)]}
      onValueChange={([v]) => v && onPick(Number(v))}
      disabled={disabled}
      className={cn("w-full *:flex-1", className)}
    >
      {presets.map((p) => (
        <ToggleGroupItem key={p} value={String(p)} className="tabular-nums">
          {formatSpeedValue(p, units)}
        </ToggleGroupItem>
      ))}
    </ToggleGroup>
  )
}

/**
 * The whole speed card section: the belt well with the readout and − / +, the slider and the presets, wired to
 * useBelt(). The caption follows what a change does: the belt's speed while it moves, the start speed while idle.
 *
 *   const belt = useBelt(useAppState())
 *   <SpeedControl controls={belt} units={units} speedKmh={telemetry?.speedKmh ?? 0} keys />
 */
export function SpeedControl({ controls, units, speedKmh, keys = false }: { controls: BeltControls; units: Units; speedKmh: number; keys?: boolean }) {
  const { caps, speed, speedMode } = controls
  if (!caps) return null
  const caption =
    speedMode === "belt" ? (controls.belt === "starting" ? "Starting at" : "Belt speed") : speedMode === "start" ? (speed === null ? "Starts at the treadmill's own speed" : "Starts at") : "Paused at"
  return (
    <div className="grid gap-3">
      <BeltWell belt={controls.belt} speedKmh={speedKmh}>
        <SpeedReadout kmh={speed} units={units} caption={caption} pending={controls.speedPending} stale={controls.stale} />
        <SpeedStepper
          onNudge={controls.nudge}
          disabled={!controls.can.speed}
          atMin={speed !== null && speed <= caps.minSpeedKmh + 1e-6}
          atMax={speed !== null && speed >= caps.maxSpeedKmh - 1e-6}
          keys={keys}
          hint={controls.speedHint}
        />
      </BeltWell>
      <SpeedSlider value={speed} caps={caps} units={units} disabled={!controls.can.speed} onChange={(kmh, commit) => controls.setSpeed(kmh, { commit })} />
      <SpeedPresets value={speed} presets={presetSpeeds(caps)} units={units} disabled={!controls.can.speed} onPick={(kmh) => controls.setSpeed(kmh, { preset: true })} />
    </div>
  )
}
