import { useQuery } from "@tanstack/react-query"
import { Bluetooth, Pause, Play, Power } from "lucide-react"
import { useEffect } from "react"
import { toast } from "sonner"

import { Providers } from "@/app/providers"
import { Button } from "@/components/ui/button"
import { Skeleton } from "@/components/ui/skeleton"
import { AnimatedNumber } from "@/components/walk/animated-number"
import { bluetoothProblem } from "@/components/walk/bluetooth-help"
import { CareMark } from "@/components/walk/care-notice"
import { ConnectionBadge } from "@/components/walk/connection-badge"
import { heatLevel } from "@/components/walk/day-heat"
import { HeatSquare } from "@/components/walk/heat-square"
import { InclineMark } from "@/components/walk/incline-switch"
import { SpeedReadout, SpeedStepper } from "@/components/walk/speed-control"
import { StepRing } from "@/components/walk/step-ring"
import { useBelt } from "@/hooks/use-belt"
import { useUnits } from "@/hooks/use-settings"
import { api } from "@/lib/api"
import { addDaysToKey } from "@/lib/dates"
import { onPopoverVisibility } from "@/lib/desktop"
import { distanceParts, durationParts, formatPercent, formatSteps, formatWeekday, formatWeekdayLetter } from "@/lib/format"
import { setLivePaused, useAppState } from "@/lib/live-state"
import { qk } from "@/lib/query-keys"
import { sound } from "@/lib/sound/sound"
import { cn } from "@/lib/utils"

/** The menu bar popover's page (/?view=mini): its own small tree, no router, no shell. */
export function MiniApp() {
  return (
    <Providers toasts="top-center">
      <MiniView />
    </Providers>
  )
}

/**
 * The menu bar view, 360px wide and at most 420px tall, on the popover's own material (the page is see-through):
 * today's ring and steps, distance and active time, Start / Pause with the speed while connected, the last seven
 * days, and the way to the main window. Live updates pause while the popover is hidden.
 */
function MiniView() {
  const live = useAppState()
  const controls = useBelt(live)
  const units = useUnits()
  const app = live.app
  const today = app?.today ?? null

  // Hidden, the popover pauses its live updates and stops whatever it is still sounding (a Start's arm, a nope).
  useEffect(
    () =>
      onPopoverVisibility((visible) => {
        setLivePaused(!visible)
        if (!visible) sound.hush()
      }),
    [],
  )

  const steps = today?.steps ?? 0
  const goal = today?.goal ?? 10_000
  const distance = distanceParts(today?.distanceKm ?? 0, units, 1)
  const walked = durationParts(today?.walkingSeconds ?? 0)
  const connected = app?.connection.phase === "connected"
  const problem = app ? bluetoothProblem(app.bluetooth) : null

  async function ui(action: "showMain" | "quit") {
    try {
      await api[action]()
    } catch (error) {
      toast.error((error as Error).message)
    }
  }

  return (
    <div className="flex max-h-[420px] w-[360px] flex-col gap-3.5 p-3.5 text-foreground">
      <section aria-label="Steps today" className={cn("flex items-center gap-4", live.offline && "opacity-55")}>
        <StepRing value={steps} goal={goal} size={92} stroke={9}>
          <span className="text-caption text-muted-foreground tabular-nums">{today ? formatPercent(Math.min(9.99, steps / goal)) : ""}</span>
        </StepRing>
        <div className="min-w-0 flex-1">
          {today ? <AnimatedNumber value={steps} className="block text-stat" /> : <Skeleton className="h-9 w-28" />}
          <p className="mt-1 flex items-baseline justify-between gap-2 text-ui text-muted-foreground">
            <span className="min-w-0 truncate">{today && steps >= goal ? <span className="text-goal">Goal reached</span> : `of ${formatSteps(goal)} steps`}</span>
            {/* While the manual incline is on, a quiet mark at the end of the line; nothing else moves for it. */}
            {connected && app?.connection.device?.profile.incline.on && <InclineMark info={app.connection.device.profile.incline} className="shrink-0" />}
          </p>
          <p className="mt-2 flex items-center gap-4 text-ui tabular-nums">
            <span>
              {distance.value} <span className="text-muted-foreground">{distance.unit}</span>
            </span>
            <span className="min-w-0 flex-1 truncate">
              {walked.value} <span className="text-muted-foreground">{walked.unit} walked</span>
            </span>
            {/* Lubrication due or the warranty ending: a small mark at the end of the line, its place kept. */}
            <CareMark app={app} onOpen={() => void ui("showMain")} className="-my-0.5" />
          </p>
        </div>
      </section>

      <section aria-label="Treadmill" className={cn("rounded-xl bg-foreground/[0.045] p-2.5 shadow-track", live.offline && "pointer-events-none opacity-55")}>
        {connected && controls.caps ? (
          <div className="flex items-center gap-2.5">
            <Button
              size="lg"
              variant={controls.belt === "running" || controls.belt === "starting" ? "outline" : "default"}
              className="h-10 w-[7.5rem] shrink-0 rounded-lg dark:bg-card"
              disabled={controls.can.pause ? false : !controls.can.start}
              loading={controls.busy === "start" || controls.busy === "pause"}
              onClick={controls.toggle}
            >
              {controls.belt === "starting" && app?.telemetry?.countdownSeconds ? (
                <span className="tabular-nums">Starting {app.telemetry.countdownSeconds}…</span>
              ) : controls.belt === "running" ? (
                <>
                  <Pause className="size-4" /> Pause
                </>
              ) : (
                <>
                  <Play className="size-4" /> {controls.belt === "paused" ? "Resume" : "Start"}
                </>
              )}
            </Button>
            <SpeedReadout kmh={controls.speed} units={units} pending={controls.speedPending} stale={controls.stale} size="display" className="min-w-0 flex-1 text-right" />
            <SpeedStepper onNudge={controls.nudge} disabled={!controls.can.speed} hint={controls.speedHint} size="icon" />
          </div>
        ) : (
          <div className="flex items-center gap-3">
            <p className="min-w-0 flex-1 text-ui text-muted-foreground">
              {problem ? problem.title : app?.connection.phase === "disconnected" ? "No treadmill connected" : "Connecting to your treadmill…"}
            </p>
            {!problem && (
              <Button
                variant="outline"
                className="shrink-0 bg-background dark:bg-card"
                loading={controls.busy === "connect"}
                disabled={!controls.can.connect || app?.connection.phase !== "disconnected"}
                onClick={() => void controls.run("connect")}
              >
                <Bluetooth /> Connect
              </Button>
            )}
          </div>
        )}
      </section>

      <WeekStrip todayKey={today?.date ?? null} />

      <footer className="-mx-1 flex items-center gap-2 border-t border-foreground/8 px-1 pt-3">
        <ConnectionBadge live={live} units={units} className="min-w-0 flex-1" />
        <Button variant="ghost" size="icon-sm" aria-label="Quit Tread" className="text-muted-foreground" onClick={() => void ui("quit")}>
          <Power />
        </Button>
        <Button variant="outline" size="sm" className="bg-background dark:bg-card" onClick={() => void ui("showMain")}>
          Open Tread
        </Button>
      </footer>
    </div>
  )
}

/** The last seven days as heat squares under their weekday letters, today ringed. */
function WeekStrip({ todayKey }: { todayKey: string | null }) {
  const from = todayKey ? addDaysToKey(todayKey, -6) : ""
  const days = useQuery({
    queryKey: qk.days(from, todayKey ?? ""),
    queryFn: () => api.days(from, todayKey!),
    enabled: !!todayKey,
    refetchInterval: 60_000,
  })
  return (
    <section aria-label="The last seven days" className="grid grid-cols-7 gap-1.5">
      {(days.data?.days ?? Array.from({ length: 7 }, () => null)).map((day, i) =>
        day ? (
          <div key={day.date} className="flex flex-col items-center gap-1.5" title={`${formatWeekday(day.date)}: ${formatSteps(day.steps)} steps`}>
            <span className={cn("text-micro text-muted-foreground", day.date === todayKey && "text-foreground")}>{formatWeekdayLetter(day.date)}</span>
            <HeatSquare level={heatLevel(day.steps, day.goal)} today={day.date === todayKey} className="h-5 w-full rounded-[4px]" />
          </div>
        ) : (
          <div key={i} className="flex flex-col items-center gap-1.5">
            <span className="h-3.5" />
            <Skeleton className="h-5 w-full rounded-[4px]" />
          </div>
        ),
      )}
    </section>
  )
}
