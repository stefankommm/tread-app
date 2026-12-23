import { Info, Radar, Search } from "lucide-react"
import { useState } from "react"

import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { Meter } from "@/components/ui/meter"
import { Skeleton } from "@/components/ui/skeleton"
import { StateDot } from "@/components/ui/state-dot"
import { bluetoothProblem } from "@/components/walk/bluetooth-help"
import type { DevicesResponse, FoundDevice } from "@/lib/api-types"
import type { LiveState } from "@/lib/live-state"

import { signal } from "./capabilities"
import type { DeviceActions } from "./use-devices"

/**
 * "Find treadmills": a scan of about 12 seconds whose finds appear as they come, each with the driver that claims
 * it, its signal, and Connect. Skeleton rows stand in while nothing has answered yet. The note says the two things
 * that make a pad invisible: another app holding its one connection, and standby.
 */
export function ScanCard({ devices, live, actions }: { devices: DevicesResponse | undefined; live: LiveState; actions: DeviceActions }) {
  // The orange button only while there is nothing else to do: a first run, with no treadmill saved yet.
  const first = devices?.saved.length === 0
  const [scanned, setScanned] = useState(false)
  const scanning = !!devices?.scanning || actions.scan.isPending
  const found = devices?.found ?? []
  const blocked = live.app ? bluetoothProblem(live.app.bluetooth) : null
  const connectedId = live.app?.connection.device?.id

  const start = () => {
    setScanned(true)
    actions.scan.mutate()
  }

  return (
    <section aria-labelledby="devices-scan">
      <div className="mb-2.5 flex flex-wrap items-end justify-between gap-3">
        <div>
          <h2 id="devices-scan" className="text-title">
            Find treadmills
          </h2>
          <p className="mt-0.5 text-ui text-muted-foreground">{blocked ? `${blocked.title}, so Tread cannot look for treadmills.` : "Looks nearby for treadmills a driver knows."}</p>
        </div>
        <Button variant={first && !found.length && !scanning ? "default" : "outline"} onClick={start} disabled={scanning || live.offline || !!blocked || !devices}>
          {scanning ? <Radar aria-hidden className="motion-safe:animate-spin [animation-duration:2.4s]" /> : <Search aria-hidden />}
          {scanning ? "Looking…" : found.length ? "Look again" : "Find treadmills"}
        </Button>
      </div>

      <div className="overflow-hidden rounded-xl border bg-card shadow-xs">
        <ul aria-live="polite" aria-busy={scanning} className="divide-y divide-border/70">
          {found.map((f) => (
            <FoundRow key={`${f.driverId}/${f.deviceId}`} found={f} connected={f.savedDeviceId !== null && f.savedDeviceId === connectedId} live={live} actions={actions} />
          ))}
          {scanning &&
            (found.length === 0 ? [0, 1] : [0]).map((i) => (
              <li key={`skeleton-${i}`} className="flex items-center gap-4 px-4 py-3.5" aria-hidden>
                <div className="grid flex-1 gap-2">
                  <Skeleton className="h-4 w-36" />
                  <Skeleton className="h-3.5 w-52" />
                </div>
                <Skeleton className="hidden h-3 w-24 @lg:block" />
                <Skeleton className="h-8 w-20" />
              </li>
            ))}
          {!scanning && found.length === 0 && (
            <li className="px-4 py-5 text-center text-body text-muted-foreground">
              {blocked ? "Bluetooth is needed to look for treadmills." : scanned ? "Nothing found. Is the treadmill switched on and awake?" : "Switch your treadmill on, then press Find treadmills."}
            </li>
          )}
        </ul>
        <div className="flex items-start gap-2.5 border-t bg-muted/40 px-4 py-3 text-ui text-muted-foreground">
          <Info aria-hidden className="mt-0.5 size-3.5 shrink-0" />
          <p>
            A treadmill talks to one app at a time: close its phone app first, or it stays hidden. A treadmill in standby does not show up either; wake it
            with its remote.
          </p>
        </div>
      </div>
    </section>
  )
}

function FoundRow({ found, connected, live, actions }: { found: FoundDevice; connected: boolean; live: LiveState; actions: DeviceActions }) {
  const strength = found.rssi === null ? null : signal(found.rssi)
  const target = found.savedDeviceId !== null ? { deviceId: found.savedDeviceId } : { candidate: { driverId: found.driverId, deviceId: found.deviceId } }
  const mine = actions.connect.isPending && JSON.stringify(actions.connect.variables) === JSON.stringify(target)
  const phase = live.app?.connection.phase
  const trying = phase === "connecting" || phase === "reconnecting"

  return (
    <li className="flex flex-wrap items-center gap-x-5 gap-y-2 px-4 py-3 duration-300 animate-in fade-in-0 slide-in-from-top-1">
      <div className="min-w-0 flex-[1_1_14rem]">
        <p className="flex items-center gap-2 text-body font-medium">
          <span className="truncate">{found.name}</span>
          {found.savedDeviceId !== null && <Badge variant="secondary">Saved</Badge>}
        </p>
        <p className="mt-0.5 truncate text-ui text-muted-foreground">{found.driverName}</p>
      </div>
      <div className="w-32">
        {strength ? (
          <Meter value={strength.share} max={1} label="Signal" valueLabel={strength.word} aria-label={`Signal ${strength.word.toLowerCase()}, ${found.rssi} dBm`} />
        ) : (
          <p className="text-ui text-muted-foreground">No radio</p>
        )}
      </div>
      {connected ? (
        <span className="flex h-8 w-24 items-center justify-end gap-2 text-body">
          <StateDot tone="live" />
          Connected
        </span>
      ) : (
        <Button variant="outline" className="w-24" aria-label={`Connect ${found.name}, found nearby`} onClick={() => actions.connect.mutate(target)} disabled={live.offline || trying} loading={mine}>
          Connect
        </Button>
      )}
    </li>
  )
}
