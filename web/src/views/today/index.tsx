import { PageFrame, PageHeader } from "@/components/page-frame"
import { ReminderLine } from "@/components/walk/care-notice"
import { ConnectionBadge } from "@/components/walk/connection-badge"
import { useBelt } from "@/hooks/use-belt"
import { useHotkeys } from "@/hooks/use-hotkeys"
import { useUnits } from "@/hooks/use-settings"
import { useAppState } from "@/lib/live-state"
import { cue } from "@/lib/sound/cues"

import { ControlCard } from "./control-card"
import { StepHero } from "./step-hero"
import { TodayTimeline } from "./today-timeline"

/**
 * Today: the day's steps in the goal ring beside the treadmill's controls, then the day hour by hour and its walks.
 * Keys: Space starts or pauses, ↑ / ↓ change the speed by one device step.
 */
export function TodayView() {
  const live = useAppState()
  const controls = useBelt(live)
  const units = useUnits()

  useHotkeys((event) => {
    if (event.key === " ") {
      // A focused button takes Space itself; doing both would start and pause at once.
      if (event.target instanceof Element && event.target.closest("button, [role=button], a")) return
      event.preventDefault()
      // A held Space starts or pauses once: its auto-repeat would knock while the command is on its way, then
      // toggle the belt back.
      if (event.repeat) return
      // Space that can do nothing now (slowing down, offline, nothing connected) still answers, softly.
      if (controls.can.pause || controls.can.start) controls.toggle()
      else cue.bump()
    } else if (event.key === "ArrowUp" || event.key === "ArrowDown") {
      if (event.target instanceof Element && event.target.closest("[role=slider], [role=radio], [role=group]")) return
      event.preventDefault()
      const up = event.key === "ArrowUp"
      const { speed, caps } = controls
      const atLimit = speed !== null && !!caps && (up ? speed >= caps.maxSpeedKmh - 1e-6 : speed <= caps.minSpeedKmh + 1e-6)
      if (controls.can.speed && !atLimit) controls.nudge(up ? 1 : -1)
      else cue.bump()
    }
  })

  // The connection line sits in a slot of its own width, starting at its left: "Walking · 3.2 km/h" turning into
  // "Slowing down" changes how long it is, and right-aligned, the dot and the name would jump with every change.
  return (
    <PageFrame header={<PageHeader title="Today" actions={<ConnectionBadge live={live} units={units} className="w-64" />} />} bodyClassName="@container">
      <div className="mx-auto flex w-full max-w-6xl flex-col gap-8 px-6 py-8 @3xl:gap-10">
        <div className="grid items-center gap-8 @3xl:grid-cols-[minmax(0,1fr)_21rem] @5xl:grid-cols-[minmax(0,1fr)_23rem] @5xl:gap-12">
          <StepHero
            today={live.app?.today ?? null}
            streak={live.app?.streakDays ?? 0}
            dimmed={live.offline}
            // Lubrication due or the warranty ending: one quiet line under the day's sources, its place always kept.
            // Under the treadmill card it fell to the page's bottom edge on a 1180×780 or 940×640 window.
            footer={<ReminderLine app={live.app} />}
          />
          <div className="mx-auto w-full max-w-[23rem] @3xl:mx-0">
            <ControlCard live={live} controls={controls} units={units} />
          </div>
        </div>
        <TodayTimeline app={live.app} units={units} />
      </div>
    </PageFrame>
  )
}
