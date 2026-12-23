import { useQuery } from "@tanstack/react-query"
import { Link } from "@tanstack/react-router"
import { AnimatePresence, motion } from "motion/react"
import { MoreHorizontal, Pause, Play, Square } from "lucide-react"

import { Button } from "@/components/ui/button"
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuSeparator, DropdownMenuTrigger } from "@/components/ui/dropdown-menu"
import { Kbd } from "@/components/ui/kbd"
import { Separator } from "@/components/ui/separator"
import { Skeleton } from "@/components/ui/skeleton"
import { StateDot } from "@/components/ui/state-dot"
import { BreakAdviceLine } from "@/components/walk/care-notice"
import { describeConnection } from "@/components/walk/connection"
import { InclineToggle } from "@/components/walk/incline-switch"
import { PadSwitchMenuItems } from "@/components/walk/pad-switches"
import { SpeedControl } from "@/components/walk/speed-control"
import type { BeltControls } from "@/hooks/use-belt"
import { usePadSwitches } from "@/hooks/use-pad-switches"
import { api } from "@/lib/api"
import { formatSteps, formatTime, type Units } from "@/lib/format"
import type { LiveState } from "@/lib/live-state"
import { qk } from "@/lib/query-keys"
import { cn } from "@/lib/utils"

import { ConnectPanel } from "./connect-panel"
import { LiveWalk } from "./live-walk"

/**
 * The treadmill card on Today: connect when nothing is connected; otherwise the belt with its speed, one big
 * Start / Pause button (and End walk while a walk is open), the 3-2-1 countdown over the card, and the walk's live
 * numbers. With no walk open the pad's own counters are left over from its last session, so they are never shown:
 * the last walk is, quietly. Everything greys out while the app is not answering.
 */
export function ControlCard({ live, controls, units }: { live: LiveState; controls: BeltControls; units: Units }) {
  const app = live.app
  return (
    <section
      aria-label="Treadmill"
      className={cn(
        "relative w-full overflow-hidden rounded-2xl border bg-card p-4 shadow-xs transition-[opacity,filter] duration-300",
        live.offline && "pointer-events-none opacity-60 grayscale",
      )}
    >
      {!app ? (
        <CardSkeleton />
      ) : app.connection.phase !== "connected" || !app.connection.device ? (
        <ConnectPanel app={app} controls={controls} />
      ) : (
        <Connected live={live} controls={controls} units={units} />
      )}
    </section>
  )
}

function Connected({ live, controls, units }: { live: LiveState; controls: BeltControls; units: Units }) {
  const app = live.app!
  const device = app.connection.device!
  const telemetry = app.telemetry
  const words = describeConnection(live, units)
  const { belt } = controls
  const countdown = belt === "starting" ? telemetry?.countdownSeconds ?? null : null
  const pad = usePadSwitches(live)

  return (
    // One column that may not grow past the card: a grid's own column otherwise widens to its widest child, and a
    // longer button label would push the whole card's content out to the right.
    <div className="grid grid-cols-[minmax(0,1fr)] gap-4">
      <header className="flex items-start gap-3">
        <div className="min-w-0 flex-1">
          <h2 className="truncate text-title">
            {device.name}
            {device.model && <span className="ml-1.5 text-ui font-normal text-muted-foreground">{device.model}</span>}
          </h2>
          {words.detail && (
            <p className="mt-0.5 flex items-center gap-1.5 text-ui text-muted-foreground tabular-nums">
              <StateDot tone={words.tone} pulse={words.pulse} />
              {words.detail}
              {/* Here there is room to say what it means for the numbers below. */}
              {controls.stale && " · numbers paused"}
            </p>
          )}
        </div>
        <DropdownMenu>
          <DropdownMenuTrigger render={<Button variant="ghost" size="icon-sm" aria-label="Treadmill options" className="-mr-1.5 -mt-0.5 text-muted-foreground" />}>
            <MoreHorizontal />
          </DropdownMenuTrigger>
          <DropdownMenuContent align="end" className="min-w-44">
            <DropdownMenuItem render={<Link to="/devices" />}>Device details</DropdownMenuItem>
            <DropdownMenuSeparator />
            {pad?.switches && (
              <>
                <PadSwitchMenuItems switches={pad.switches} onChange={pad.set} />
                <DropdownMenuSeparator />
              </>
            )}
            <DropdownMenuItem disabled={controls.busy !== null} onClick={() => void controls.run("disconnect")}>
              Disconnect
            </DropdownMenuItem>
          </DropdownMenuContent>
        </DropdownMenu>
      </header>

      <SpeedControl controls={controls} units={units} speedKmh={telemetry?.speedKmh ?? 0} keys />

      <div className="flex gap-2">
        <PrimaryButton controls={controls} />
        {controls.sessionOpen && (
          <Button variant="outline" size="lg" className="h-11 shrink-0 rounded-lg px-4" disabled={!controls.can.end} loading={controls.busy === "end"} onClick={() => void controls.run("end")}>
            <Square className="size-3.5" />
            End walk
          </Button>
        )}
      </div>

      {/* The manual incline, when the profile says the user can switch it: there from the moment it connects. */}
      <InclineToggle deviceId={device.id} info={device.profile.incline} disabled={live.offline} />

      {app.session ? (
        <>
          <Separator />
          <LiveWalk session={app.session} caps={device.capabilities} units={units} moving={controls.moving} stale={controls.stale} incline={device.profile.incline} />
          {/* The key hints, or the break advice once the belt has run past it (Settings): one kept line. */}
          <BreakAdviceLine beltRun={app.beltRun}>
            <KeyHints />
          </BreakAdviceLine>
        </>
      ) : (
        <div className="grid gap-2">
          <LastWalk date={app.today.date} />
          <BreakAdviceLine beltRun={app.beltRun}>
            <KeyHints />
          </BreakAdviceLine>
        </div>
      )}

      <Countdown seconds={countdown} onCancel={() => void controls.run("pause")} />
    </div>
  )
}

function KeyHints() {
  return (
    <p className="flex items-center justify-center gap-1.5 text-caption text-muted-foreground">
      <Kbd size="sm">Space</Kbd> starts and pauses · <Kbd size="sm">↑</Kbd>
      <Kbd size="sm">↓</Kbd> change speed
    </p>
  )
}

/**
 * "Last walk · 2,388 steps · 18:20": today's last finished walk, from the same day query as the timeline below. Its
 * line is kept while it loads or when there was none today, so the card does not grow when it arrives.
 */
function LastWalk({ date }: { date: string }) {
  const day = useQuery({ queryKey: qk.day(date), queryFn: () => api.day(date) })
  const last = day.data?.sessions.findLast((s) => !s.live)
  return (
    <p className="h-4 truncate text-center text-ui leading-4 text-muted-foreground tabular-nums">
      {last && (
        <>
          Last walk · <span className="text-foreground">{formatSteps(last.steps)}</span> steps · {formatTime(last.endedAt)}
        </>
      )}
    </p>
  )
}

/** Start walking / Pause / Resume: what the one big button does follows the belt. */
function PrimaryButton({ controls }: { controls: BeltControls }) {
  const { belt, can, busy } = controls
  const pausing = belt === "running" || belt === "starting"
  const label = belt === "stopping" ? "Slowing down" : pausing ? "Pause" : belt === "paused" ? "Resume" : "Start walking"
  return (
    <Button
      size="lg"
      variant={pausing || belt === "stopping" ? "outline" : "default"}
      className="h-11 min-w-0 flex-1 rounded-lg text-title"
      disabled={pausing ? !can.pause : !can.start}
      loading={busy === "start" || busy === "pause"}
      onClick={controls.toggle}
    >
      {pausing ? <Pause className="size-4" /> : <Play className="size-4" />}
      <span className="truncate">{label}</span>
      {/* No key hint while the belt slows: Space does nothing then, and the longer label needs the room. */}
      {belt !== "stopping" && (
        <Kbd size="sm" className={cn("ml-1", pausing ? "" : "bg-orange-950/10 text-orange-950")}>
          Space
        </Kbd>
      )}
    </Button>
  )
}

/** The treadmill's own 3-2-1, large over the card, each digit springing in. */
function Countdown({ seconds, onCancel }: { seconds: number | null; onCancel: () => void }) {
  return (
    <AnimatePresence>
      {seconds !== null && seconds > 0 && (
        <motion.div
          key="countdown"
          role="status"
          aria-live="assertive"
          className="absolute inset-0 z-10 flex flex-col items-center justify-center bg-card/85 backdrop-blur-sm"
          initial={{ opacity: 0 }}
          animate={{ opacity: 1 }}
          exit={{ opacity: 0 }}
          transition={{ duration: 0.2 }}
        >
          <p className="text-body text-muted-foreground">The belt starts in</p>
          <div className="relative grid h-36 w-28 place-items-center">
            <AnimatePresence mode="popLayout" initial={false}>
              <motion.span
                key={seconds}
                className="text-[8rem] leading-none font-semibold tracking-[-0.05em] text-primary tabular-nums"
                initial={{ opacity: 0, scale: 0.6 }}
                animate={{ opacity: 1, scale: 1 }}
                exit={{ opacity: 0, scale: 1.3 }}
                transition={{ type: "spring", stiffness: 380, damping: 26 }}
              >
                {seconds}
              </motion.span>
            </AnimatePresence>
          </div>
          <Button variant="ghost" size="sm" onClick={onCancel}>
            Cancel
          </Button>
        </motion.div>
      )}
    </AnimatePresence>
  )
}

function CardSkeleton() {
  return (
    <div className="grid gap-4" aria-busy>
      <Skeleton className="h-5 w-32" />
      <Skeleton className="h-20 w-full rounded-xl" />
      <Skeleton className="h-2 w-full" />
      <Skeleton className="h-8 w-full rounded-[10px]" />
      <Skeleton className="h-11 w-full rounded-lg" />
    </div>
  )
}
