import { CloudOff } from "lucide-react"

import { PageFrame, PageHeader } from "@/components/page-frame"
import { Button } from "@/components/ui/button"
import { EmptyState } from "@/components/ui/empty-state"
import { useUnits } from "@/hooks/use-settings"
import { useAppState } from "@/lib/live-state"
import { plural } from "@/lib/format"

import { CareSection } from "./care-card"
import { ConnectedCard } from "./connected-card"
import { DriversCard } from "./drivers-card"
import { SavedDevices } from "./saved-devices"
import { ScanCard } from "./scan-card"
import { useDeviceActions, useDevices } from "./use-devices"

/**
 * Treadmills and drivers: the one connected now, the ones Tread knows, finding new ones, and the drivers that make
 * them speak. The connection itself comes from the live state; lists come from GET /api/devices.
 */
export function DevicesView() {
  const live = useAppState()
  const units = useUnits()
  const devices = useDevices()
  const actions = useDeviceActions()
  const saved = devices.data?.saved ?? null
  const connected = live.app?.connection.phase === "connected"

  return (
    <PageFrame header={<PageHeader title="Devices" caption={saved?.length ? plural(saved.length, "treadmill") : undefined} />} bodyClassName="@container">
      {devices.isError && !devices.data ? (
        <EmptyState
          size="lg"
          className="h-full"
          icon={<CloudOff />}
          title="Devices could not be loaded"
          description={devices.error.message}
          action={
            <Button variant="outline" onClick={() => void devices.refetch()}>
              Try again
            </Button>
          }
        />
      ) : (
        <div className="mx-auto flex w-full max-w-3xl flex-col gap-8 px-6 py-6 pb-24">
          <ConnectedCard live={live} units={units} actions={actions} saved={saved} drivers={devices.data?.drivers ?? []} />
          {/* The treadmill comes before its care: connected, the card above is it; otherwise its row in the list is. */}
          {connected ? (
            <>
              <CareSection live={live} saved={saved} units={units} />
              <SavedDevices saved={saved} live={live} actions={actions} />
            </>
          ) : (
            <>
              <SavedDevices saved={saved} live={live} actions={actions} />
              <CareSection live={live} saved={saved} units={units} />
            </>
          )}
          <ScanCard devices={devices.data} live={live} actions={actions} />
          <DriversCard devices={devices.data} />
        </div>
      )}
    </PageFrame>
  )
}
