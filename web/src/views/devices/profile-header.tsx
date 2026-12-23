import { Cpu, Pencil, Puzzle } from "lucide-react"
import { useState, type ReactNode } from "react"

import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { StateDot } from "@/components/ui/state-dot"
import type { describeConnection } from "@/components/walk/connection"
import { useDeviceProfile } from "@/hooks/use-device-profile"
import type { ConnectedDevice } from "@/lib/api-types"

import { ProductLink, SpecSection } from "./profile-facts"
import { PhotoStage } from "./profile-photo"
import { ProfileSheet } from "./profile-sheet"
import { productLine } from "./profile-words"

/**
 * The connected treadmill as a thing you own: its photo (drop a new one on it), its name with what it is sold as, how
 * the link is doing and the driver, the product page, then its manual incline and its specifications. Edit opens the
 * profile in a sheet. Everything comes from the profile the API returns; a treadmill with none still reads complete
 * (a drawing for the photo, no empty sections).
 */
export function ProfileHeader({
  device,
  words,
  virtual,
  disabled,
  action,
  menu,
  title,
  totals,
  controls,
  footer,
}: {
  device: ConnectedDevice
  words: ReturnType<typeof describeConnection>
  virtual: boolean
  disabled: boolean
  /** Disconnect, on the right of the name. */
  action: ReactNode
  /** A "…" menu after it (Forget). */
  menu?: ReactNode
  /** In place of the plain name: the name renamed in place (DeviceName). */
  title?: ReactNode
  /** What it has recorded ("136 walks · 575,294 steps"), quietly after the driver. */
  totals?: ReactNode
  /** Under the specifications: the "About this treadmill" disclosure. */
  footer?: ReactNode
  /** What the user sets on it (the incline, the treadmill's own switches), between the header and the specifications;
   * given the way to the edit sheet. */
  controls?: (edit: () => void) => ReactNode
}) {
  const [editing, setEditing] = useState(false)
  const profile = useDeviceProfile(device.id)
  const summary = device.profile
  const line = productLine(summary.productName, device.model, device.name)

  return (
    <>
      <div className="grid gap-x-5 gap-y-4 @xl:grid-cols-[14rem_minmax(0,1fr)]">
        <PhotoStage deviceId={device.id} summary={summary} name={device.name} editable={!disabled} />
        <div className="flex min-w-0 flex-col">
          <div className="flex items-start gap-2">
            <div className="min-w-0 flex-1">
              {title ?? (
                <p className="truncate text-heading" title={device.name}>
                  {device.name}
                </p>
              )}
              {line && (
                <p className="truncate text-body text-muted-foreground" title={line}>
                  {line}
                </p>
              )}
            </div>
            <Button variant="ghost" onClick={() => setEditing(true)} disabled={disabled} aria-label={`Edit ${device.name}`}>
              <Pencil data-icon="inline-start" aria-hidden />
              Edit
            </Button>
            {action}
            {menu}
          </div>
          <div className="mt-2 flex flex-wrap items-center gap-2 text-ui text-muted-foreground">
            <span className="flex items-center gap-1.5">
              <StateDot tone={words.tone} pulse={words.pulse} />
              {words.detail ?? "Connected"}
            </span>
            <Badge variant="outline" title="The driver that talks to this treadmill">
              {virtual ? <Cpu aria-hidden /> : <Puzzle aria-hidden />}
              {device.driverName}
            </Badge>
            {totals && <span className="tabular-nums">{totals}</span>}
          </div>
          {/* Its line is kept while the profile loads, so the link arriving moves nothing. */}
          <div className="mt-auto flex h-6 items-end pt-1">{profile.data?.productUrl && <ProductLink url={profile.data.productUrl} />}</div>
        </div>
      </div>

      {controls?.(() => setEditing(true))}

      <div className="mt-5 border-t pt-5">
        <SpecSection profile={profile.data} failed={profile.isError} onRetry={() => void profile.refetch()} onEdit={() => setEditing(true)} disabled={disabled} />
      </div>

      {footer}

      <ProfileSheet deviceId={device.id} name={device.name} summary={summary} open={editing} onOpenChange={setEditing} />
    </>
  )
}
