import { Bluetooth, Check, ChevronDown, MoreHorizontal, Unplug } from "lucide-react"
import { useState, type ReactNode } from "react"

import { Button } from "@/components/ui/button"
import { Collapsible, CollapsiblePanel, CollapsibleTrigger } from "@/components/ui/collapsible"
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "@/components/ui/dropdown-menu"
import { DataList, DataListItem, DataListLabel, DataListValue } from "@/components/ui/data-list"
import { Skeleton } from "@/components/ui/skeleton"
import { Spinner } from "@/components/ui/spinner"
import { bluetoothProblem } from "@/components/walk/bluetooth-help"
import { describeConnection } from "@/components/walk/connection"
import { InclineRow } from "@/components/walk/incline-switch"
import { PadSwitchRows } from "@/components/walk/pad-switches"
import { TrotNotice } from "@/components/walk/trot-notice"
import { usePadSwitches } from "@/hooks/use-pad-switches"
import { useTrot } from "@/hooks/use-trot"
import type { ConnectedDevice, Driver, SavedDevice } from "@/lib/api-types"
import type { Units } from "@/lib/format"
import type { LiveState } from "@/lib/live-state"

import { capabilityWords } from "./capabilities"
import { ProfileHeader } from "./profile-header"
import { AutoConnectSwitch, DeviceName, DeviceTotals, ForgetDialog } from "./saved-devices"
import type { DeviceActions } from "./use-devices"

/**
 * The treadmill Tread is talking to, or what it is doing about one: connected (name, driver, its own switches, what
 * it can do, its details, Disconnect), on its way (scanning, connecting, reconnecting), or nothing (with Connect, the
 * last problem in words, and a word about Trot when it runs on this Mac).
 */
export function ConnectedCard({
  live,
  units,
  actions,
  saved,
  drivers,
}: {
  live: LiveState
  units: Units
  actions: DeviceActions
  saved: SavedDevice[] | null
  drivers: Driver[]
}) {
  const hasSaved = !!saved?.length
  const app = live.app
  const trot = useTrot(live).data
  if (!app) {
    return (
      <Frame>
        <div className="flex items-center gap-3">
          <Skeleton className="size-11 rounded-xl" />
          <div className="grid gap-2">
            <Skeleton className="h-4 w-40" />
            <Skeleton className="h-3.5 w-28" />
          </div>
        </div>
      </Frame>
    )
  }

  const words = describeConnection(live, units)
  const { phase, device, problem } = app.connection

  if (phase === "connected" && device) return <Connected device={device} saved={saved?.find((d) => d.id === device.id) ?? null} virtual={drivers.find((d) => d.id === device.driverId)?.transport === "virtual"} words={words} units={units} live={live} actions={actions} />

  const busy = phase === "scanning" || phase === "connecting" || phase === "reconnecting"
  const blocked = bluetoothProblem(app.bluetooth)
  return (
    <Frame>
      <div className="flex flex-wrap items-center gap-x-4 gap-y-3">
        <span className="flex size-11 shrink-0 items-center justify-center rounded-xl bg-muted text-muted-foreground [&_svg]:size-5">
          {busy ? <Spinner aria-hidden role={undefined} className="size-5" /> : <Unplug aria-hidden />}
        </span>
        <div className="min-w-0 flex-1">
          <p className="flex items-center gap-2 text-title">
            {busy ? words.title : "No treadmill connected"}
            {busy && words.detail && <span className="text-body font-normal text-muted-foreground">{words.detail}</span>}
          </p>
          <p className="mt-0.5 text-ui text-muted-foreground">
            {blocked
              ? `${blocked.title}.`
              : busy
                ? phase === "reconnecting"
                  ? "The link dropped. Tread keeps trying; walk on, nothing is lost."
                  : "Wake the treadmill with its remote if it is asleep."
                : problem
                  ? problem
                  : hasSaved
                    ? "Connect to your treadmill, or find a new one below."
                    : "Find your treadmill below to connect it the first time."}
          </p>
        </div>
        {busy ? (
          <Button variant="outline" onClick={() => actions.disconnect.mutate()} disabled={live.offline} loading={actions.disconnect.isPending}>
            Stop trying
          </Button>
        ) : (
          hasSaved && (
            <Button onClick={() => actions.connect.mutate({})} disabled={live.offline || !!blocked} loading={actions.connect.isPending}>
              <Bluetooth aria-hidden />
              Connect
            </Button>
          )
        )}
      </div>
      <TrotNotice trot={trot} className="pt-4" />
    </Frame>
  )
}

function Frame({ children }: { children: ReactNode }) {
  return <section aria-label="Connected treadmill" className="rounded-2xl border bg-card p-5 shadow-xs">{children}</section>
}

function Connected({
  device,
  saved,
  virtual,
  words,
  units,
  live,
  actions,
}: {
  device: ConnectedDevice
  /** Its saved entry (totals, Connect by itself, Forget); null while the list loads. */
  saved: SavedDevice | null
  virtual: boolean
  words: ReturnType<typeof describeConnection>
  units: Units
  live: LiveState
  actions: DeviceActions
}) {
  const facts: [string, string][] = [
    ...(device.manufacturer ? ([["Maker", device.manufacturer]] as [string, string][]) : []),
    ...(device.model ? ([["Model", device.model]] as [string, string][]) : []),
    ...(device.firmware ? ([["Firmware", device.firmware]] as [string, string][]) : []),
    ...Object.entries(device.details),
  ]
  const pad = usePadSwitches(live)
  const incline = device.profile.incline.adjustment !== "none"
  const [forgetting, setForgetting] = useState(false)
  return (
    <Frame>
      {/* Its photo, name, product, link and driver, then its incline and specifications (profile-header.tsx). */}
      <ProfileHeader
        device={device}
        words={words}
        virtual={virtual}
        disabled={live.offline}
        action={
          <Button variant="outline" onClick={() => actions.disconnect.mutate()} disabled={live.offline} loading={actions.disconnect.isPending}>
            Disconnect
          </Button>
        }
        menu={
          <DropdownMenu>
            <DropdownMenuTrigger render={<Button variant="ghost" size="icon" aria-label={`More for ${device.name}`} title="More" disabled={live.offline || !saved} />}>
              <MoreHorizontal aria-hidden />
            </DropdownMenuTrigger>
            <DropdownMenuContent align="end" className="min-w-44">
              <DropdownMenuItem variant="destructive" onClick={() => setForgetting(true)}>
                Forget {device.name}…
              </DropdownMenuItem>
            </DropdownMenuContent>
          </DropdownMenu>
        }
        title={saved && <DeviceName device={saved} actions={actions} disabled={live.offline} large />}
        totals={saved && <>· <DeviceTotals device={saved} /></>}
        // Everything the user switches sits together, right under the name: the incline first, then the treadmill's
        // own switches. The specifications (reference) come after, then what it can do and its details, folded away.
        controls={(edit) =>
          (incline || pad || saved) && (
            <div className="mt-5 grid gap-3.5 border-t pt-5">
              <h3 className="-mb-1 text-ui text-muted-foreground">On the treadmill</h3>
              {incline && <InclineRow deviceId={device.id} info={device.profile.incline} disabled={live.offline} onEdit={edit} />}
              {pad &&
                (pad.switches ? (
                  <PadSwitchRows switches={pad.switches} onChange={pad.set} />
                ) : (
                  <div className="grid gap-3.5" aria-busy>
                    <Skeleton className="h-10 w-full" />
                    <Skeleton className="h-10 w-full" />
                  </div>
                ))}
              {/* Tread's own switch for it, last: whether it connects when the treadmill wakes. */}
              {saved && (
                <div className="flex items-start justify-between gap-4">
                  <div className="min-w-0">
                    <p className="text-body">Connect by itself</p>
                    <p className="text-ui text-pretty text-muted-foreground">Tread connects to it when it is on and nearby.</p>
                  </div>
                  <AutoConnectSwitch device={saved} actions={actions} disabled={live.offline} label={false} className="mt-0.5 flex" />
                </div>
              )}
            </div>
          )
        }
        footer={<AboutTreadmill device={device} units={units} facts={facts} />}
      />

      <ForgetDialog device={forgetting ? saved : null} actions={actions} onClose={() => setForgetting(false)} />
    </Frame>
  )
}

/**
 * "About this treadmill": what it can do and its details (maker, model, firmware, protocol, address), closed by default
 * at the bottom of the card. It opens downward only, so nothing above it moves.
 */
function AboutTreadmill({ device, units, facts }: { device: ConnectedDevice; units: Units; facts: [string, string][] }) {
  return (
    <Collapsible className="mt-5 border-t pt-3">
      <CollapsibleTrigger
        render={
          <Button variant="ghost" size="sm" className="group/about -ml-2.5 text-muted-foreground">
            About this treadmill
            <ChevronDown aria-hidden className="transition-transform duration-200 group-data-[panel-open]/about:rotate-180 motion-reduce:transition-none" />
          </Button>
        }
      />
      <CollapsiblePanel>
        <div className="grid gap-x-8 gap-y-5 pt-3 @2xl:grid-cols-2">
          <div>
            <h3 className="mb-2.5 text-ui text-muted-foreground">What it can do</h3>
            <ul className="grid gap-2 text-body">
              {capabilityWords(device.capabilities, units).map((w) => (
                <li key={w} className="flex items-start gap-2">
                  <Check className="mt-0.5 size-3.5 shrink-0 text-muted-foreground" aria-hidden />
                  {w}
                </li>
              ))}
            </ul>
          </div>
          {facts.length > 0 && (
            <div>
              <h3 className="mb-2.5 text-ui text-muted-foreground">Details</h3>
              <DataList className="gap-y-2 select-text">
                {facts.map(([label, value]) => (
                  <DataListItem key={label}>
                    <DataListLabel>{label}</DataListLabel>
                    <DataListValue className="tabular-nums">{value}</DataListValue>
                  </DataListItem>
                ))}
              </DataList>
            </div>
          )}
        </div>
      </CollapsiblePanel>
    </Collapsible>
  )
}
