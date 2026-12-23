import { Slider } from "@/components/ui/slider"
import { ToggleGroup, ToggleGroupItem } from "@/components/ui/toggle-group"
import { CHARACTER_COPY, type CharacterName } from "@/lib/sound/characters"
import { saveSoundSettings, useSoundSettings } from "@/lib/sound/settings"
import { sound } from "@/lib/sound/sound"
import { cn } from "@/lib/utils"

let lastPreview = -Infinity

/**
 * The volume, 0–100 (70 is the palette's own level). It applies while dragged; on release `done` plays at the new
 * volume, even with sounds off, so the change can be heard.
 */
export function VolumeSlider({ id, className }: { id?: string; className?: string }) {
  const { volume } = useSoundSettings()
  // The width sits on a wrapper: the slider's own `data-horizontal:w-full` outranks a plain width class, and inside
  // a settings row (a shrink-0 cell with no width of its own) it then collapsed to nothing.
  return (
    <div className={cn("w-44", className)}>
      <Slider
        id={id}
        aria-label="Volume"
        value={[volume]}
        min={0}
        max={100}
        step={1}
        onValueChange={(v) => saveSoundSettings({ volume: Array.isArray(v) ? v[0] : v })}
        onValueCommitted={() => {
          // Arrow keys commit on every press, and a preview skips the usual gaps: a held arrow is heard every 250 ms.
          const now = performance.now()
          if (now - lastPreview < 250) return
          lastPreview = now
          sound.play("done", { origin: "preview" })
        }}
        getAriaValueText={(text) => `${text} of 100`}
      />
    </div>
  )
}

/** Tine / Soft / Clear. A change is heard at once, in the new character (unless sounds are off). */
export function CharacterSwitch({ labelledBy }: { labelledBy?: string }) {
  const { character, level } = useSoundSettings()
  return (
    <ToggleGroup
      variant="segmented"
      aria-labelledby={labelledBy}
      aria-label={labelledBy ? undefined : "Character"}
      value={[character]}
      onValueChange={([v]) => {
        if (!v) return
        saveSoundSettings({ character: v as CharacterName })
        if (level !== "off") sound.play("done", { origin: "preview" })
      }}
    >
      {(Object.keys(CHARACTER_COPY) as CharacterName[]).map((c) => (
        <ToggleGroupItem key={c} value={c}>
          {CHARACTER_COPY[c].label}
        </ToggleGroupItem>
      ))}
    </ToggleGroup>
  )
}
