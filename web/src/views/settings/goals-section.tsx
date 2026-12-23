import { useId } from "react"

import { ToggleGroup, ToggleGroupItem } from "@/components/ui/toggle-group"
import type { Settings } from "@/lib/api-types"
import { formatCompact } from "@/lib/format"
import type { LiveState } from "@/lib/live-state"
import { cue } from "@/lib/sound/cues"

import { DraftNumberField } from "./draft-number"
import { SettingRow, SettingsSection } from "./settings-layout"

const PRESETS = [6000, 8000, 10_000, 12_000, 15_000]
const INCH_M = 0.0254

/** The daily goal (a field and quick picks) and the stride length, with when the stride is used at all. */
export function GoalsSection({ settings, save, live }: { settings: Settings; save: (change: Partial<Settings>) => void; live: LiveState }) {
  const goalId = useId()
  const strideId = useId()
  const imperial = settings.units === "imperial"
  const stride = imperial ? Math.round(settings.strideLengthM / INCH_M) : Math.round(settings.strideLengthM * 100)
  const device = live.app?.connection.device

  return (
    <SettingsSection id="settings-goals" title="Goal" description="What a good day is. Every day in the calendar and the trends is measured against it.">
      <SettingRow label="Daily step goal" labelFor={goalId} description="The ring on Today fills up to it, and a streak counts the days that reach it.">
        <div className="flex flex-col items-end gap-2">
          <DraftNumberField
            id={goalId}
            value={settings.dailyStepGoal}
            onCommit={(dailyStepGoal) => save({ dailyStepGoal })}
            min={1000}
            max={100_000}
            step={500}
            largeStep={1000}
            unit="steps"
            className="w-44"
          />
          <ToggleGroup
            variant="segmented"
            aria-label="Common goals"
            value={PRESETS.includes(settings.dailyStepGoal) ? [String(settings.dailyStepGoal)] : []}
            onValueChange={([v]) => v && (cue.tick(), save({ dailyStepGoal: Number(v) }))}
          >
            {PRESETS.map((p) => (
              <ToggleGroupItem key={p} value={String(p)} aria-label={`${p} steps`} className="px-2.5 tabular-nums">
                {formatCompact(p).toLowerCase()}
              </ToggleGroupItem>
            ))}
          </ToggleGroup>
        </div>
      </SettingRow>
      <SettingRow
        label="Stride length"
        labelFor={strideId}
        description={
          <>
            Used only for a treadmill that measures distance but does not count steps: the steps are worked out as distance divided by your stride.
            {device &&
              (device.capabilities.reportsSteps
                ? ` Your ${device.name} counts steps itself, so it does not need this.`
                : ` Your ${device.name} does not count steps, so this matters for it.`)}{" "}
            A good guess is 0.41 times your height.
          </>
        }
      >
        <DraftNumberField
          id={strideId}
          value={stride}
          onCommit={(v) => save({ strideLengthM: imperial ? Math.round(v * INCH_M * 1000) / 1000 : v / 100 })}
          min={imperial ? 16 : 40}
          max={imperial ? 48 : 120}
          step={1}
          unit={imperial ? "in" : "cm"}
          className="w-36"
        />
      </SettingRow>
    </SettingsSection>
  )
}
