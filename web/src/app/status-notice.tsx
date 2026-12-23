import { Bluetooth, BluetoothOff, Unplug } from "lucide-react"
import type { ReactNode } from "react"

import { Button } from "@/components/ui/button"
import { bluetoothProblem } from "@/components/walk/bluetooth-help"
import { useNow } from "@/hooks/use-now"
import { formatAgo } from "@/lib/format"
import { refreshAppState, type LiveState } from "@/lib/live-state"
import { cn } from "@/lib/utils"

/**
 * What is wrong with the app as a whole, pinned to the bottom of the page panel: the app is not answering, or
 * Bluetooth is off, not allowed or missing. A card rather than a bar across the top, so nothing in the page moves
 * when it comes and goes. `bluetooth={false}` leaves Bluetooth out (Today's control card already explains it).
 */
export function StatusNotice({ live, bluetooth = true }: { live: LiveState; bluetooth?: boolean }) {
  if (live.link === "unreachable") {
    return (
      <Notice icon={<Unplug />} title="Tread is not answering" action={<Button variant="outline" size="sm" onClick={() => void refreshAppState()}>Try now</Button>}>
        The app may have quit or be busy. <Stale at={live.app?.now ?? null} /> This window reconnects by itself as soon as Tread is back.
      </Notice>
    )
  }
  const problem = bluetooth && live.app && live.link !== "noAccess" ? bluetoothProblem(live.app.bluetooth) : null
  if (problem) {
    return (
      <Notice icon={live.app?.bluetooth === "resetting" ? <Bluetooth /> : <BluetoothOff />} title={problem.title} tone="warning">
        {problem.description}
      </Notice>
    )
  }
  return null
}

function Stale({ at }: { at: string | null }) {
  const now = useNow()
  if (!at) return null
  return <>What you see is from {formatAgo(at, now)}.</>
}

function Notice({ icon, title, children, action, tone = "destructive" }: { icon: ReactNode; title: string; children: ReactNode; action?: ReactNode; tone?: "destructive" | "warning" }) {
  return (
    <div className="pointer-events-none absolute inset-x-4 bottom-4 z-status flex justify-center">
      <div
        role="alert"
        className="pointer-events-auto flex w-full max-w-lg items-start gap-3 rounded-xl bg-popover p-3.5 pr-3 shadow-floating-md duration-300 animate-in fade-in-0 slide-in-from-bottom-2"
      >
        <span className={cn("mt-0.5 flex size-8 shrink-0 items-center justify-center rounded-lg [&_svg]:size-4", tone === "destructive" ? "bg-destructive/10 text-destructive" : "bg-warning/12 text-warning")}>
          {icon}
        </span>
        <div className="min-w-0 flex-1">
          <p className="text-title leading-snug">{title}</p>
          <p className="mt-0.5 text-body text-muted-foreground">{children}</p>
        </div>
        {action && <div className="shrink-0 self-center">{action}</div>}
      </div>
    </div>
  )
}
