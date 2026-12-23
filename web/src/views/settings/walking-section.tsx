import { useId } from "react"

import { Switch } from "@/components/ui/switch"
import type { Settings } from "@/lib/api-types"
import { speedParts } from "@/lib/format"
import type { LiveState } from "@/lib/live-state"
import { cue } from "@/lib/sound/cues"

import { DraftNumberField } from "./draft-number"
import { SettingRow, SettingsSection } from "./settings-layout"

const KM_PER_MILE = 1.609344
// Without a treadmill connected, the range a walking pad usually has.
const FALLBACK = { minSpeedKmh: 1, maxSpeedKmh: 6 }

/** The start speed (or the treadmill's own) and connecting by itself. */
export function WalkingSection({ settings, save, live }: { settings: Settings; save: (change: Partial<Settings>) => void; live: LiveState }) {
  const speedId = useId()
  const ownId = useId()
  const autoId = useId()
  const breakId = useId()
  const breakOnId = useId()
  // 0 is off (Settings.sessionAdvisoryMinutes: 0-600, 60 by default).
  const breakOn = settings.sessionAdvisoryMinutes > 0
  const imperial = settings.units === "imperial"
  const caps = live.app?.connection.device?.capabilities ?? FALLBACK
  const toShown = (kmh: number) => Math.round((imperial ? kmh / KM_PER_MILE : kmh) * 10) / 10
  const unit = speedParts(0, settings.units).unit
  const set = settings.startSpeedKmh !== null

  return (
    <SettingsSection id="settings-walking" title="Walking" description="How a walk begins, when to rest, and how Tread finds your treadmill.">
      <SettingRow
        label="Start speed"
        labelFor={ownId}
        description={set ? "The belt goes to this speed as soon as a walk starts." : "The belt starts at the treadmill's own speed, usually its slowest."}
      >
        <div className="flex items-center gap-3">
          <DraftNumberField
            id={speedId}
            aria-label="Start speed"
            disabled={!set}
            value={set ? toShown(settings.startSpeedKmh!) : null}
            onCommit={(v) => save({ startSpeedKmh: Math.round((imperial ? v * KM_PER_MILE : v) * 10) / 10 })}
            min={toShown(caps.minSpeedKmh)}
            max={toShown(caps.maxSpeedKmh)}
            step={0.1}
            largeStep={0.5}
            format={{ minimumFractionDigits: 1, maximumFractionDigits: 1 }}
            unit={unit}
            className="w-40"
          />
          <Switch
            id={ownId}
            aria-label="Set a start speed"
            checked={set}
            onCheckedChange={(on) => {
              cue.toggle(on)
              save({ startSpeedKmh: on ? 2.5 : null })
            }}
          />
        </div>
      </SettingRow>
      <SettingRow
        label="Suggest a break"
        labelFor={breakOnId}
        description={
          breakOn
            ? `After ${settings.sessionAdvisoryMinutes} min of belt time without a 10-minute pause, Today suggests a rest. The belt never stops by itself.`
            : "Tread never suggests a break."
        }
      >
        <div className="flex items-center gap-3">
          <DraftNumberField
            id={breakId}
            aria-label="Suggest a break after"
            disabled={!breakOn}
            value={breakOn ? settings.sessionAdvisoryMinutes : null}
            onCommit={(v) => save({ sessionAdvisoryMinutes: Math.round(v) })}
            min={1}
            max={600}
            step={5}
            largeStep={15}
            format={{ maximumFractionDigits: 0 }}
            unit="min"
            className="w-40"
          />
          <Switch
            id={breakOnId}
            aria-label="Suggest a break"
            checked={breakOn}
            onCheckedChange={(on) => {
              cue.toggle(on)
              save({ sessionAdvisoryMinutes: on ? 60 : 0 })
            }}
          />
        </div>
      </SettingRow>
      <SettingRow
        label="Connect by itself"
        labelFor={autoId}
        description="When a treadmill you have connected before is switched on nearby, Tread connects to it without asking. Each treadmill can opt out on Devices."
      >
        <Switch
          id={autoId}
          checked={settings.autoConnect}
          onCheckedChange={(autoConnect) => {
            cue.toggle(autoConnect)
            save({ autoConnect })
          }}
        />
      </SettingRow>
    </SettingsSection>
  )
}
