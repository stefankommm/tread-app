import { Play, Square } from "lucide-react"
import { useEffect, useRef, useState, type KeyboardEvent } from "react"

import { Button } from "@/components/ui/button"
import { SectionLabel } from "@/components/ui/section-label"
import { Sheet, SheetContent, SheetDescription, SheetFooter, SheetHeader, SheetTitle } from "@/components/ui/sheet"
import { useUnits } from "@/hooks/use-settings"
import type { Capabilities } from "@/lib/api-types"
import type { Units } from "@/lib/format"
import { useAppState } from "@/lib/live-state"
import { isWhole } from "@/lib/sound/cues"
import { recipeFor, soundInfo, speedRun, type SoundName } from "@/lib/sound/palette"
import { useSoundSettings } from "@/lib/sound/settings"
import { sound, type Handle, type Step } from "@/lib/sound/sound"

import { CharacterSwitch, VolumeSlider } from "./sound-controls"

type Range = Pick<Capabilities, "minSpeedKmh" | "maxSpeedKmh"> | null

interface Row {
  label: string
  /** Whose recipe the row shows (its feel). */
  sound: SoundName
  when: string
  steps: (range: Range, units: Units) => Step[]
}

const one = (name: SoundName): Row["steps"] => () => [{ name, at: 0 }]

/** The ladder's whole-number rungs on this treadmill, or every other rung without one. */
function detentAt(degree: number, range: Range, units: Units): boolean {
  if (!range) return degree % 2 === 0
  return isWhole(Math.round((range.minSpeedKmh + ((range.maxSpeedKmh - range.minSpeedKmh) * degree) / 10) * 10) / 10, units)
}

const runSteps = (from: number, to: number, at: number): Step[] => {
  const degrees = speedRun(from, to)
  return degrees.map((degree, i) => ({
    name: "speed",
    at: at + i * 30,
    params: { degree, direction: 1, detent: i === degrees.length - 1 },
    gainDb: i === degrees.length - 1 ? 0 : -6,
  }))
}

const GROUPS: { title: string; rows: Row[] }[] = [
  {
    title: "Moving around",
    rows: [
      { label: "tick", sound: "tick", when: "The calendar's cursor moves a day; a small choice in Settings.", steps: one("tick") },
      { label: "tick.lit", sound: "tick.lit", when: "The cursor lands on a day that met its goal.", steps: one("tick.lit") },
      { label: "turn.next", sound: "turn.next", when: "The calendar pages to a later month or week.", steps: one("turn.next") },
      { label: "turn.prev", sound: "turn.prev", when: "The calendar pages to an earlier month or week.", steps: one("turn.prev") },
      { label: "zoom.in", sound: "zoom.in", when: "W, or Week: the calendar leans in.", steps: one("zoom.in") },
      { label: "zoom.out", sound: "zoom.out", when: "M, or Month: the calendar leans back.", steps: one("zoom.out") },
      { label: "home", sound: "home", when: "T, or Today: the calendar comes back to today.", steps: one("home") },
      {
        label: "view",
        sound: "view",
        when: "A view is chosen with 1–5 or the sidebar. Each has its note, Today lowest.",
        steps: () => [1, 2, 3, 4, 5].map((view, i) => ({ name: "view", at: i * 180, params: { view } })),
      },
      { label: "toggle.on", sound: "toggle.on", when: "A day's panel opens; a switch turns on.", steps: one("toggle.on") },
      { label: "toggle.off", sound: "toggle.off", when: "The panel closes; a switch turns off; something is removed.", steps: one("toggle.off") },
      { label: "bump", sound: "bump", when: "A key that can change nothing: the view you are on, the calendar's edge, the top speed.", steps: one("bump") },
    ],
  },
  {
    title: "The belt",
    rows: [
      { label: "arm", sound: "arm", when: "Start or Resume, with the button or Space.", steps: one("arm") },
      {
        label: "count",
        sound: "count",
        when: "3, 2, 1 before the belt moves, when your treadmill is muted.",
        steps: () => [0, 1000, 2000].map((at) => ({ name: "count", at })),
      },
      { label: "start", sound: "start", when: "The belt moves after Tread started it (always, with the treadmill muted).", steps: one("start") },
      { label: "pause", sound: "pause", when: "You pause; with the treadmill muted, also a pause from its handset.", steps: one("pause") },
      {
        label: "speed",
        sound: "speed",
        when: "The speed changes: higher is faster, a brighter ring on whole numbers.",
        steps: (range, units) =>
          Array.from({ length: 11 }, (_, degree) => ({ name: "speed", at: degree * 120, params: { degree, direction: 1, detent: detentAt(degree, range, units) } })),
      },
      { label: "speed preset", sound: "speed", when: "A speed preset: a quick run up or down to it.", steps: () => runSteps(2, 7, 0) },
      { label: "saved", sound: "saved", when: "A walk of a minute or more ends and is kept.", steps: one("saved") },
    ],
  },
  {
    title: "Answers",
    rows: [
      { label: "done", sound: "done", when: "Something is saved: steps added, a number typed in, an import finished.", steps: one("done") },
      { label: "nope", sound: "nope", when: "Something did not go through.", steps: one("nope") },
      { label: "link.up", sound: "link.up", when: "The treadmill connects.", steps: one("link.up") },
      { label: "link.down", sound: "link.down", when: "You disconnect it.", steps: one("link.down") },
      { label: "lost", sound: "lost", when: "The treadmill drops out during a walk, or Tread stops answering.", steps: one("lost") },
    ],
  },
  {
    title: "The day",
    rows: [
      { label: "goal", sound: "goal", when: "Today's steps reach the goal. Once a day.", steps: one("goal") },
      { label: "goal.best", sound: "goal.best", when: "…and pass your best day so far.", steps: one("goal.best") },
    ],
  },
]

/** About twelve seconds of a walk as Tread would voice it with the treadmill muted. */
const WALK: Step[] = [
  { name: "arm", at: 0 },
  { name: "count", at: 1000 },
  { name: "count", at: 2000 },
  { name: "count", at: 3000 },
  { name: "start", at: 3250 },
  ...runSteps(2, 6, 4000),
  { name: "speed", at: 4700, params: { degree: 7, direction: 1 } },
  { name: "speed", at: 5200, params: { degree: 8, direction: 1, detent: true } },
  { name: "pause", at: 6700 },
  { name: "arm", at: 7700 },
  { name: "start", at: 8500 },
  { name: "goal", at: 10_000 },
  { name: "pause", at: 12_000 },
  { name: "saved", at: 12_600 },
]

/** When the last of `steps` has died away, in ms. */
function lengthOf(steps: Step[]): number {
  return Math.max(...steps.map((s) => s.at + Math.max(...recipeFor(s.name, s.params).voices.map((v) => v.at + v.attack + v.hold + v.decay))))
}

/**
 * Every sound Tread makes, to audition by ear: grouped, each with what it means and when it plays, with the
 * character and volume at hand to compare. Previews play whatever the level, at the current volume and character.
 * ↑ ↓ move between rows, Space or Enter plays one, Esc closes.
 */
export function SoundCheck({ open, onOpenChange }: { open: boolean; onOpenChange: (open: boolean) => void }) {
  return (
    <Sheet open={open} onOpenChange={onOpenChange}>
      <SheetContent side="right" className="w-[26rem] p-0 sm:max-w-[26rem]">
        {open && <SoundCheckBody />}
      </SheetContent>
    </Sheet>
  )
}

function SoundCheckBody() {
  const { level } = useSoundSettings()
  const units = useUnits()
  const range = useAppState().app?.connection.device?.capabilities ?? null
  const [playing, setPlaying] = useState<"set" | "walk" | null>(null)
  const current = useRef<{ handle: Handle; timer: ReturnType<typeof setTimeout> } | null>(null)

  const stop = () => {
    if (!current.current) return
    current.current.handle.cancel()
    clearTimeout(current.current.timer)
    current.current = null
    sound.hush()
    setPlaying(null)
  }
  const start = (what: "set" | "walk") => {
    const was = playing
    stop()
    if (was === what) return
    let steps = WALK
    if (what === "set") {
      steps = []
      let at = 0
      for (const row of GROUPS.flatMap((g) => g.rows)) {
        const rowSteps = row.steps(range, units).map((s) => ({ ...s, at: s.at + at }))
        steps.push(...rowSteps)
        at = lengthOf(rowSteps) + 600
      }
    }
    current.current = { handle: sound.run(steps, "preview"), timer: setTimeout(() => setPlaying(null), lengthOf(steps)) }
    setPlaying(what)
  }

  // The sheet opening is a gesture: the engine starts here, and its meter runs while the sheet is open.
  useEffect(() => {
    sound.unlock()
    sound.meter(true)
    return () => {
      sound.meter(false)
      if (current.current) {
        current.current.handle.cancel()
        clearTimeout(current.current.timer)
        sound.hush()
      }
    }
  }, [])

  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if (event.key !== "ArrowUp" && event.key !== "ArrowDown") return
    event.preventDefault()
    const buttons = [...event.currentTarget.querySelectorAll<HTMLButtonElement>("[data-sound-row]")]
    const at = buttons.indexOf(document.activeElement as HTMLButtonElement)
    const next = at < 0 ? 0 : Math.min(buttons.length - 1, Math.max(0, at + (event.key === "ArrowDown" ? 1 : -1)))
    buttons[next]?.focus()
  }

  return (
    <>
      <SheetHeader>
        <SheetTitle>Sound check</SheetTitle>
        <SheetDescription>Every sound Tread makes. Switch the character to compare.</SheetDescription>
        <div className="mt-3 grid gap-3">
          <div className="flex flex-wrap items-center gap-3">
            <CharacterSwitch />
            <VolumeSlider className="w-32" />
          </div>
          {level === "off" && <p className="text-ui text-muted-foreground">Sounds are off. Previews still play.</p>}
          <EngineStatus />
        </div>
      </SheetHeader>

      <div className="min-h-0 flex-1 scroll-y-stable border-t px-5 pt-3 pb-5" onKeyDown={onKeyDown}>
        {GROUPS.map((group) => (
          <section key={group.title} aria-label={group.title} className="mt-3 first:mt-0">
            <SectionLabel render="h3" className="mb-1">
              {group.title}
            </SectionLabel>
            <ul className="divide-y divide-border/70">
              {group.rows.map((row) => (
                <li key={row.label} className="flex items-start gap-3 py-2.5">
                  <Button
                    data-sound-row
                    variant="outline"
                    size="icon-sm"
                    aria-label={`Play ${row.label}`}
                    className="mt-0.5"
                    onClick={() => sound.run(row.steps(range, units), "preview")}
                  >
                    <Play />
                  </Button>
                  <div className="min-w-0 flex-1">
                    <p className="text-body font-medium tabular-nums">{row.label}</p>
                    <p className="text-ui text-pretty text-muted-foreground">{soundInfo(row.sound).feel}</p>
                    <p className="mt-0.5 text-ui text-pretty">{row.when}</p>
                  </div>
                </li>
              ))}
            </ul>
          </section>
        ))}
      </div>

      <SheetFooter className="justify-start">
        <Button variant="outline" onClick={() => start("set")}>
          {playing === "set" ? <Square /> : <Play />}
          {playing === "set" ? "Stop" : "Play the set"}
        </Button>
        <Button variant="outline" onClick={() => start("walk")}>
          {playing === "walk" ? <Square /> : <Play />}
          {playing === "walk" ? "Stop" : "Play a walk"}
        </Button>
      </SheetFooter>
    </>
  )
}

/** "Sound engine: running · 48 kHz · latency 12 ms", and a level meter so output shows even with the speakers off. */
function EngineStatus() {
  const [status, setStatus] = useState(sound.status)
  const bar = useRef<HTMLSpanElement>(null)

  useEffect(() => {
    const timer = setInterval(() => setStatus(sound.status()), 500)
    let frame = 0
    const draw = () => {
      // -60..0 dBFS across 120 px.
      const rms = sound.level()
      const dbfs = rms > 0 ? 20 * Math.log10(rms) : -60
      if (bar.current) bar.current.style.width = `${Math.max(0, Math.min(1, (dbfs + 60) / 60)) * 120}px`
      frame = requestAnimationFrame(draw)
    }
    frame = requestAnimationFrame(draw)
    return () => {
      clearInterval(timer)
      cancelAnimationFrame(frame)
    }
  }, [])

  return (
    <div className="flex items-center gap-3 text-caption text-muted-foreground tabular-nums">
      <span className="min-w-0 flex-1 truncate">
        {status
          ? `Sound engine: ${status.state} · ${Math.round(status.sampleRate / 1000)} kHz · latency ${status.latencyMs} ms`
          : "Sound engine: not started"}
      </span>
      <span aria-hidden className="h-1.5 w-[120px] shrink-0 overflow-hidden rounded-full bg-(--track-fill)">
        <span ref={bar} className="block h-full w-0 rounded-full bg-primary" />
      </span>
    </div>
  )
}
