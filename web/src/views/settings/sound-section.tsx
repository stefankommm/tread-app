import { useId, useState } from "react"

import { Button } from "@/components/ui/button"
import { Switch } from "@/components/ui/switch"
import { ToggleGroup, ToggleGroupItem } from "@/components/ui/toggle-group"
import { CHARACTER_COPY } from "@/lib/sound/characters"
import { cue } from "@/lib/sound/cues"
import { saveSoundSettings, useSoundSettings, type SoundLevel } from "@/lib/sound/settings"
import { sound, useCallState } from "@/lib/sound/sound"

import { SettingRow, SettingsSection } from "./settings-layout"
import { SoundCheck } from "./sound-check"
import { CharacterSwitch, VolumeSlider } from "./sound-controls"

/**
 * Tread's sounds: how many, how loud, which character, whether the treadmill speaks for itself, and the sound check
 * where every one can be heard. Kept on this Mac (lib/sound/settings.ts), like the theme.
 */
export function SoundSection() {
  const s = useSoundSettings()
  const call = useCallState()
  const levelId = useId()
  const volumeId = useId()
  const characterId = useId()
  const padId = useId()
  const callId = useId()
  const [checking, setChecking] = useState(false)

  return (
    <>
      <SettingsSection id="settings-sound" title="Sound" description="Small sounds for what you do and what your treadmill does. They stay under a call and never get loud.">
        <SettingRow
          label="Sounds"
          labelId={levelId}
          description="All: keys, clicks, the belt and your day. Essential: only the belt, your goal and when something goes wrong. Tread never makes a sound while you type."
        >
          <ToggleGroup
            variant="segmented"
            aria-labelledby={levelId}
            value={[s.level]}
            onValueChange={([v]) => {
              if (!v) return
              saveSoundSettings({ level: v as SoundLevel })
              // Heard at the new level's door: a tick for All or Essential, nothing for Off.
              if (v !== "off") sound.play("tick", { origin: "preview" })
            }}
          >
            <ToggleGroupItem value="all">All</ToggleGroupItem>
            <ToggleGroupItem value="essential">Essential</ToggleGroupItem>
            <ToggleGroupItem value="off">Off</ToggleGroupItem>
          </ToggleGroup>
        </SettingRow>
        <SettingRow label="Volume" labelFor={volumeId} description="Relative to your Mac's volume. Let go to hear it.">
          <VolumeSlider id={volumeId} />
        </SettingRow>
        <SettingRow label="Character" labelId={characterId} description={CHARACTER_COPY[s.character].description}>
          <CharacterSwitch labelledBy={characterId} />
        </SettingRow>
        <SettingRow
          label="My treadmill beeps"
          labelFor={padId}
          description="Turn off if you muted your treadmill. Tread then counts you in 3‑2‑1, tells you when the belt moves, and answers the handset."
        >
          <Switch
            id={padId}
            checked={s.padBeeps}
            onCheckedChange={(padBeeps) => {
              saveSoundSettings({ padBeeps })
              cue.toggle(padBeeps)
            }}
          />
        </SettingRow>
        {call.known && (
          <SettingRow
            label="Quieter during calls"
            labelFor={callId}
            description="While your microphone is in use, only the belt, your goal and problems make a sound, a little softer."
          >
            <Switch
              id={callId}
              checked={s.quietInCalls}
              onCheckedChange={(quietInCalls) => {
                saveSoundSettings({ quietInCalls })
                cue.toggle(quietInCalls)
              }}
            />
          </SettingRow>
        )}
        <SettingRow label="Sound check" description="Hear every sound Tread makes.">
          <Button variant="outline" onClick={() => setChecking(true)}>
            Sound check…
          </Button>
        </SettingRow>
      </SettingsSection>
      <SoundCheck open={checking} onOpenChange={setChecking} />
    </>
  )
}
