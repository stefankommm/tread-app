import { ChevronDown, Pencil, Trash2 } from "lucide-react"
import { useId, useState, type KeyboardEvent } from "react"

import { AlertDialog, AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogMedia, AlertDialogPopup, AlertDialogTitle } from "@/components/ui/alert-dialog"
import { Button } from "@/components/ui/button"
import { Collapsible, CollapsiblePanel, CollapsibleTrigger } from "@/components/ui/collapsible"
import { Input } from "@/components/ui/input"
import { Skeleton } from "@/components/ui/skeleton"
import { StateDot } from "@/components/ui/state-dot"
import { Switch } from "@/components/ui/switch"
import { InclineRow } from "@/components/walk/incline-switch"
import { useDeviceProfile } from "@/hooks/use-device-profile"
import { useNow } from "@/hooks/use-now"
import type { SavedDevice } from "@/lib/api-types"
import { formatAgo, formatSteps, plural } from "@/lib/format"
import type { LiveState } from "@/lib/live-state"
import { cn } from "@/lib/utils"

import { ProductLink, SpecSection } from "./profile-facts"
import { PhotoStage } from "./profile-photo"
import { ProfileSheet } from "./profile-sheet"
import { productLine } from "./profile-words"
import type { DeviceActions } from "./use-devices"

/**
 * The treadmills Tread knows, other than the one connected now (the card above holds its switch, totals and Forget):
 * each with its photo, its name (renamed in place), what it is and what it has recorded, its own auto-connect switch,
 * Connect, Forget behind a question, and its profile (incline, specifications, Edit) unfolded under the row. Not shown
 * when the connected one is the only one. `saved` null while loading.
 */
export function SavedDevices({ saved: all, live, actions }: { saved: SavedDevice[] | null; live: LiveState; actions: DeviceActions }) {
  const [forgetting, setForgetting] = useState<SavedDevice | null>(null)
  const saved = all?.filter((d) => !d.connected) ?? null

  if (saved?.length === 0) return null
  return (
    <section aria-labelledby="devices-saved">
      <h2 id="devices-saved" className="mb-2.5 text-title">
        Your treadmills
      </h2>
      <div className="divide-y divide-border/70 rounded-xl border bg-card shadow-xs">
        {saved
          ? saved.map((device) => <SavedRow key={device.id} device={device} live={live} actions={actions} onForget={() => setForgetting(device)} />)
          : [0, 1].map((i) => (
              <div key={i} className="flex items-center gap-3 p-4">
                <div className="grid flex-1 gap-2">
                  <Skeleton className="h-4 w-40" />
                  <Skeleton className="h-3.5 w-64" />
                </div>
                <Skeleton className="h-8 w-20" />
              </div>
            ))}
      </div>

      <ForgetDialog device={forgetting} actions={actions} onClose={() => setForgetting(null)} />
    </section>
  )
}

/** "Forget CyberPad?", asked before a saved treadmill is forgotten; `device` null when closed. */
export function ForgetDialog({ device, actions, onClose }: { device: SavedDevice | null; actions: DeviceActions; onClose: () => void }) {
  // The name stays while the dialog closes, rather than turning into "Forget ?".
  const [last, setLast] = useState(device)
  if (device && device !== last) setLast(device)
  const shown = device ?? last
  return (
    <AlertDialog open={!!device} onOpenChange={(open) => !open && onClose()}>
      <AlertDialogPopup>
        <AlertDialogHeader>
          <AlertDialogMedia>
            <Trash2 className="text-destructive" />
          </AlertDialogMedia>
          <AlertDialogTitle>Forget {shown?.name}?</AlertDialogTitle>
          <AlertDialogDescription>
            Tread stops connecting to it. {shown && shown.sessions > 0 ? `Its ${plural(shown.sessions, "walk")} stay` : "Your walks stay"} in your history. To
            use it again, find it with Find treadmills.
          </AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <Button variant="ghost" onClick={onClose}>
            Cancel
          </Button>
          <Button variant="danger" loading={actions.forget.isPending} onClick={() => device && actions.forget.mutate(device, { onSettled: onClose })}>
            Forget
          </Button>
        </AlertDialogFooter>
      </AlertDialogPopup>
    </AlertDialog>
  )
}

/** "136 walks · 575,294 steps", or "No walks yet". */
export function DeviceTotals({ device }: { device: SavedDevice }) {
  return device.sessions > 0 ? (
    <>
      <span className="text-foreground">{plural(device.sessions, "walk")}</span> · {formatSteps(device.steps)} steps
    </>
  ) : (
    <>No walks yet</>
  )
}

/** The "Connect by itself" switch of a saved treadmill, with its label. */
export function AutoConnectSwitch({
  device,
  actions,
  disabled,
  label = true,
  className,
}: {
  device: SavedDevice
  actions: DeviceActions
  disabled: boolean
  /** false where the words stand beside it already (the connected card's row): the switch keeps its own name. */
  label?: boolean
  className?: string
}) {
  const id = useId()
  return (
    <div className={className ?? "flex items-center gap-2"}>
      <Switch id={id} aria-label={`Connect by itself: ${device.name}`} checked={device.autoConnect} disabled={disabled} onCheckedChange={(autoConnect) => actions.update.mutate({ id: device.id, change: { autoConnect } })} />
      {label && (
        <label htmlFor={id} className="cursor-pointer text-ui text-muted-foreground select-none">
          Connect by itself
        </label>
      )}
    </div>
  )
}

function SavedRow({ device, live, actions, onForget }: { device: SavedDevice; live: LiveState; actions: DeviceActions; onForget: () => void }) {
  const phase = live.app?.connection.phase
  const trying = phase === "scanning" || phase === "connecting" || phase === "reconnecting"
  const bluetoothOn = live.app?.bluetooth === "poweredOn"
  const connecting = actions.connect.isPending && actions.connect.variables?.deviceId === device.id
  const [editing, setEditing] = useState(false)
  const [open, setOpen] = useState(false)
  const line = [productLine(device.profile.productName, device.model, device.name), device.driverName].filter(Boolean).join(" · ")
  // The connected one shows all of this in the card above.
  const details = !device.connected

  return (
    <Collapsible open={open && details} onOpenChange={setOpen}>
      <div className="flex flex-wrap items-center gap-x-5 gap-y-3 px-4 py-3.5">
        {/* Its photo, small; a click opens the profile. */}
        <button type="button" onClick={() => setEditing(true)} disabled={live.offline} aria-label={`Photo and profile of ${device.name}`} className="w-24 shrink-0 rounded-xl outline-none focus-ring disabled:pointer-events-none">
          <PhotoStage deviceId={device.id} summary={device.profile} name={device.name} />
        </button>
        <div className="min-w-0 flex-[1_1_14rem]">
          <DeviceName device={device} actions={actions} disabled={live.offline} />
          <p className="mt-0.5 truncate text-ui text-muted-foreground tabular-nums">
            {line}
          </p>
          <p className="mt-1.5 text-ui text-muted-foreground tabular-nums">
            <DeviceTotals device={device} />
            {!device.connected && device.lastConnectedAt && (
              <>
                {" "}
                · last connected <Ago at={device.lastConnectedAt} />
              </>
            )}
          </p>
        </div>

        <AutoConnectSwitch device={device} actions={actions} disabled={live.offline} />

        <div className="flex items-center gap-1.5">
          {device.connected ? (
            <span className="flex h-8 items-center gap-2 px-2.5 text-body">
              <StateDot tone="live" />
              Connected
            </span>
          ) : (
            <Button
              variant="outline"
              aria-label={`Connect ${device.name}`}
              onClick={() => actions.connect.mutate({ deviceId: device.id })}
              disabled={live.offline || !bluetoothOn || trying}
              loading={connecting}
            >
              Connect
            </Button>
          )}
          {details && (
            <CollapsibleTrigger
              render={<Button variant="ghost" size="icon" aria-label={`Details of ${device.name}`} title="Details" className="group/details" />}
            >
              <ChevronDown aria-hidden className="transition-transform duration-200 group-data-[panel-open]/details:rotate-180 motion-reduce:transition-none" />
            </CollapsibleTrigger>
          )}
          <Button variant="ghost" size="icon" aria-label={`Forget ${device.name}`} title="Forget" onClick={onForget} disabled={live.offline}>
            <Trash2 aria-hidden />
          </Button>
        </div>
      </div>
      {details && (
        <CollapsiblePanel>
          <SavedDetails device={device} disabled={live.offline} onEdit={() => setEditing(true)} />
        </CollapsiblePanel>
      )}
      <ProfileSheet deviceId={device.id} name={device.name} summary={device.profile} open={editing} onOpenChange={setEditing} />
    </Collapsible>
  )
}

/** A saved treadmill's profile, unfolded under its row: its manual incline and its specifications. */
function SavedDetails({ device, disabled, onEdit }: { device: SavedDevice; disabled: boolean; onEdit: () => void }) {
  const profile = useDeviceProfile(device.id)
  return (
    <div className="grid gap-5 px-4 pt-1 pb-4">
      {device.profile.incline.adjustment !== "none" && <InclineRow deviceId={device.id} info={device.profile.incline} disabled={disabled} onEdit={onEdit} />}
      <SpecSection profile={profile.data} failed={profile.isError} onRetry={() => void profile.refetch()} onEdit={onEdit} disabled={disabled} />
      {/* With no specifications, "Add specifications" above is the way in: no second button. */}
      {(!profile.data || profile.data.specs.length > 0) && (
        <div className="flex min-h-7 flex-wrap items-center justify-between gap-3">
          <span className="min-w-0">{profile.data?.productUrl && <ProductLink url={profile.data.productUrl} />}</span>
          <Button variant="outline" size="sm" onClick={onEdit} disabled={disabled}>
            <Pencil data-icon="inline-start" aria-hidden />
            Edit
          </Button>
        </div>
      )}
    </div>
  )
}

/** "3 h ago", kept current by the minute clock without re-rendering the row. */
function Ago({ at }: { at: string }) {
  const now = useNow()
  return <>{formatAgo(at, now)}</>
}

/** The device's name; a click (or the pencil) turns it into a field. Enter or leaving the field saves, Esc cancels. */
export function DeviceName({ device, actions, disabled, large = false }: { device: SavedDevice; actions: DeviceActions; disabled: boolean; large?: boolean }) {
  const [draft, setDraft] = useState<string | null>(null)

  const save = () => {
    const name = draft?.trim()
    setDraft(null)
    if (name && name !== device.name) actions.update.mutate({ id: device.id, change: { name } })
  }
  const onKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
    if (event.key === "Enter") save()
    else if (event.key === "Escape") {
      event.stopPropagation()
      setDraft(null)
    }
  }

  if (draft !== null) {
    return (
      <Input
        autoFocus
        aria-label="Name"
        value={draft}
        maxLength={60}
        onChange={(e) => setDraft(e.target.value)}
        onBlur={save}
        onKeyDown={onKeyDown}
        onFocus={(e) => e.currentTarget.select()}
        className={cn("-my-1 -ml-2.5 max-w-72", large ? "pointer-fine:sm:text-heading" : "pointer-fine:sm:text-title")}
      />
    )
  }
  return (
    <button
      type="button"
      disabled={disabled}
      onClick={() => setDraft(device.name)}
      className={cn("group/name -mx-1 flex max-w-full items-center gap-1.5 rounded-sm px-1 text-left outline-none focus-ring disabled:pointer-events-none", large ? "text-heading" : "text-title")}
      aria-label={`Rename ${device.name}`}
    >
      <span className="truncate">{device.name}</span>
      <Pencil aria-hidden className="size-3.5 shrink-0 text-muted-foreground opacity-0 transition-opacity group-hover/name:opacity-100 group-focus-visible/name:opacity-100" />
    </button>
  )
}
