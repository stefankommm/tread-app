import { useQuery } from "@tanstack/react-query"
import { Link } from "@tanstack/react-router"
import { Bluetooth, BluetoothOff, BluetoothSearching } from "lucide-react"

import { Button } from "@/components/ui/button"
import { Callout } from "@/components/ui/callout"
import { bluetoothProblem } from "@/components/walk/bluetooth-help"
import { TrotNotice } from "@/components/walk/trot-notice"
import type { BeltControls } from "@/hooks/use-belt"
import { useTrot } from "@/hooks/use-trot"
import { api } from "@/lib/api"
import type { AppState } from "@/lib/api-types"
import { useAppState } from "@/lib/live-state"
import { qk } from "@/lib/query-keys"
import { cn } from "@/lib/utils"

const STEPS = ["Find", "Connect", "Ready"] as const

/**
 * The control card while no treadmill is connected: why (Bluetooth off or not allowed, nothing connected, the last
 * attempt failed and why), the Connect button, and while it works, how far it got (find, connect, ready). While Trot,
 * another app for the pad, runs on this Mac, a word that it may be holding the pad.
 */
export function ConnectPanel({ app, controls }: { app: AppState; controls: BeltControls }) {
  const devices = useQuery({ queryKey: qk.devices, queryFn: api.devices, staleTime: 60_000 })
  const trot = useTrot(useAppState()).data
  const problem = bluetoothProblem(app.bluetooth)
  const { phase, problem: failed, autoConnect } = app.connection
  const trying = phase === "scanning" || phase === "connecting" || phase === "reconnecting"
  const firstTime = devices.data?.saved.length === 0
  const step = phase === "scanning" || phase === "reconnecting" ? 0 : phase === "connecting" ? 1 : -1

  if (problem) {
    return (
      <Panel icon={<BluetoothOff />} title={problem.title} tone="warning">
        {problem.description}
      </Panel>
    )
  }

  return (
    <Panel
      icon={trying ? <BluetoothSearching /> : <Bluetooth />}
      title={trying ? (phase === "reconnecting" ? "Getting the treadmill back" : "Connecting your treadmill") : firstTime ? "Set up your treadmill" : "Connect your treadmill"}
      pulse={trying}
    >
      {trying
        ? "Keep the treadmill switched on and close to this Mac."
        : firstTime
          ? "Switch your treadmill on and keep it close to this Mac. Tread finds it and remembers it."
          : autoConnect
            ? "Tread connects by itself when your treadmill is switched on nearby. You can also connect now."
            : "Switch your treadmill on, then connect."}
      <div className="mt-5 grid w-full gap-2">
        <Button size="lg" variant={trying ? "secondary" : "default"} className="h-11 rounded-lg text-title" loading={controls.busy === "connect"} disabled={!controls.can.connect || trying} onClick={() => void controls.run("connect")}>
          {trying ? (phase === "connecting" ? "Connecting…" : "Looking for your treadmill…") : "Connect"}
        </Button>
        {trying && (
          <Button variant="ghost" size="sm" disabled={controls.busy !== null} onClick={() => void controls.run("disconnect")}>
            Stop trying
          </Button>
        )}
      </div>
      {trying && (
        <ol aria-label="Progress" className="mt-4 flex w-full items-center gap-2 text-caption text-muted-foreground">
          {STEPS.map((label, i) => (
            <li key={label} className="flex flex-1 flex-col gap-1.5" aria-current={i === step ? "step" : undefined}>
              <span className={cn("h-1 overflow-hidden rounded-full bg-(--track-fill)")}>
                <span className={cn("block h-full rounded-full bg-primary transition-[width] duration-700 ease-panel", i < step ? "w-full" : i === step ? "w-1/2 motion-safe:animate-pulse" : "w-0")} />
              </span>
              <span className={cn(i === step && "text-foreground")}>{label}</span>
            </li>
          ))}
        </ol>
      )}
      {failed && !trying && (
        <Callout tone="destructive" className="mt-4 w-full text-left">
          {failed}
        </Callout>
      )}
      {firstTime && !trying && (
        <p className="mt-4 text-ui text-muted-foreground">
          Another kind of treadmill?{" "}
          <Link to="/devices" className="text-foreground underline decoration-border underline-offset-2 hover:decoration-current">
            See supported devices
          </Link>
        </p>
      )}
      <TrotNotice trot={trot} className="pt-4" />
    </Panel>
  )
}

function Panel({ icon, title, children, tone = "neutral", pulse = false }: { icon: React.ReactNode; title: string; children: React.ReactNode; tone?: "neutral" | "warning"; pulse?: boolean }) {
  return (
    <div className="flex flex-col items-center px-2 py-4 text-center">
      <span
        className={cn(
          "relative mb-4 flex size-12 items-center justify-center rounded-2xl [&_svg]:size-5",
          tone === "warning" ? "bg-warning/12 text-warning" : "bg-primary/10 text-primary",
        )}
      >
        {pulse && <span aria-hidden className="absolute inset-0 rounded-2xl bg-primary/15 motion-safe:animate-ping" />}
        {icon}
      </span>
      <h2 className="text-title">{title}</h2>
      <div className="mt-1 flex w-full flex-col items-center text-body text-balance text-muted-foreground">{children}</div>
    </div>
  )
}
