import { Footprints, Monitor, Moon, Sun } from "lucide-react"
import { useId, useState } from "react"

import { RadioGroup, RadioGroupItem } from "@/components/ui/radio-group"
import { ToggleGroup, ToggleGroupItem } from "@/components/ui/toggle-group"
import type { Settings } from "@/lib/api-types"
import { formatSpeed, formatSteps } from "@/lib/format"
import type { LiveState } from "@/lib/live-state"
import { cue } from "@/lib/sound/cues"
import { cn } from "@/lib/utils"

import { SettingRow, SettingsSection } from "./settings-layout"
import { setTheme, storedTheme, type Theme } from "./theme"

/** Units, the first day of the week, what the menu bar shows, and the theme (the only one kept on this Mac only). */
export function AppSection({ settings, save, live }: { settings: Settings; save: (change: Partial<Settings>) => void; live: LiveState }) {
  const unitsId = useId()
  const weekId = useId()
  const menuId = useId()
  const themeId = useId()
  const [theme, pick] = useState<Theme>(storedTheme)

  return (
    <SettingsSection id="settings-app" title="Appearance and app" description="How numbers, weeks and the menu bar read. The theme is kept on this Mac.">
      <SettingRow label="Units" labelId={unitsId} description="Tread keeps everything in kilometres; this changes only what you see.">
        <ToggleGroup variant="segmented" aria-labelledby={unitsId} value={[settings.units]} onValueChange={([v]) => v && (cue.tick(), save({ units: v as Settings["units"] }))}>
          <ToggleGroupItem value="metric">Kilometres</ToggleGroupItem>
          <ToggleGroupItem value="imperial">Miles</ToggleGroupItem>
        </ToggleGroup>
      </SettingRow>
      <SettingRow label="Week starts on" labelId={weekId} description="For the calendar, the weekly totals and the year heatmap.">
        <ToggleGroup
          variant="segmented"
          aria-labelledby={weekId}
          value={[settings.weekStartsOn]}
          onValueChange={([v]) => v && (cue.tick(), save({ weekStartsOn: v as Settings["weekStartsOn"] }))}
        >
          <ToggleGroupItem value="monday">Monday</ToggleGroupItem>
          <ToggleGroupItem value="sunday">Sunday</ToggleGroupItem>
        </ToggleGroup>
      </SettingRow>
      <SettingRow label="Menu bar" labelId={menuId} description="What sits next to Tread's icon at the top of the screen." stacked>
        <MenuBarChoice value={settings.menuBar} onChange={(menuBar) => (cue.tick(), save({ menuBar }))} labelledBy={menuId} live={live} units={settings.units} />
      </SettingRow>
      <SettingRow label="Theme" labelId={themeId}>
        <ToggleGroup
          variant="segmented"
          aria-labelledby={themeId}
          value={[theme]}
          onValueChange={([v]) => {
            if (!v) return
            cue.tick()
            pick(v as Theme)
            setTheme(v as Theme)
          }}
        >
          <ToggleGroupItem value="system">
            <Monitor aria-hidden />
            System
          </ToggleGroupItem>
          <ToggleGroupItem value="light">
            <Sun aria-hidden />
            Light
          </ToggleGroupItem>
          <ToggleGroupItem value="dark">
            <Moon aria-hidden />
            Dark
          </ToggleGroupItem>
        </ToggleGroup>
      </SettingRow>
    </SettingsSection>
  )
}

/** The three menu bar options as cards, each with a little menu bar showing today's real numbers. */
function MenuBarChoice({
  value,
  onChange,
  labelledBy,
  live,
  units,
}: {
  value: Settings["menuBar"]
  onChange: (value: Settings["menuBar"]) => void
  labelledBy: string
  live: LiveState
  units: Settings["units"]
}) {
  const steps = formatSteps(live.app?.today.steps ?? 0)
  const speed = formatSpeed(live.app?.telemetry?.speedKmh || 3.2, units)
  const options: { value: Settings["menuBar"]; title: string; preview: string | null }[] = [
    { value: "steps", title: "Steps", preview: steps },
    { value: "stepsAndSpeed", title: "Steps and speed while walking", preview: `${steps} · ${speed}` },
    { value: "iconOnly", title: "Just the icon", preview: null },
  ]
  return (
    <RadioGroup aria-labelledby={labelledBy} value={value} onValueChange={(v) => onChange(v as Settings["menuBar"])} className="grid gap-2 @2xl:grid-cols-3">
      {options.map((o) => (
        <label
          key={o.value}
          className="flex cursor-pointer flex-col gap-3 rounded-lg border p-3 transition-colors hover:bg-foreground/[0.03] has-data-checked:border-foreground/25 has-data-checked:shadow-sm has-focus-visible:outline-2 has-focus-visible:outline-offset-2 has-focus-visible:outline-ring"
        >
          {/* A sliver of the macOS menu bar, right-aligned like the real one. */}
          {/* One line, as in the real menu bar: in a narrow column the other items give way, never the preview. */}
          <span aria-hidden className="flex h-7 items-center justify-end gap-2.5 overflow-hidden rounded-md bg-muted px-2.5 text-caption text-muted-foreground">
            <span className="h-1.5 w-6 min-w-0 rounded-full bg-muted-foreground/25" />
            <span className={cn("flex shrink-0 items-center gap-1 whitespace-nowrap text-foreground tabular-nums", !o.preview && "pr-0.5")}>
              <Footprints className="size-3.5" />
              {o.preview}
            </span>
            <span className="h-1.5 w-4 min-w-0 rounded-full bg-muted-foreground/25" />
          </span>
          <span className="flex items-start gap-2 text-body">
            <RadioGroupItem value={o.value} className="mt-0.5 [--focus-ring-color:transparent]" />
            {o.title}
          </span>
        </label>
      ))}
    </RadioGroup>
  )
}
