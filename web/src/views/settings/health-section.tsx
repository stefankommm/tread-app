import { useQuery } from "@tanstack/react-query"
import { Smartphone } from "lucide-react"
import { useId } from "react"

import { ChoiceCard, RadioGroup } from "@/components/ui/radio-group"
import { Skeleton } from "@/components/ui/skeleton"
import { useNow } from "@/hooks/use-now"
import { api } from "@/lib/api"
import type { Settings } from "@/lib/api-types"
import { formatAgo, formatDayShort, formatTime } from "@/lib/format"
import { qk } from "@/lib/query-keys"
import { cue } from "@/lib/sound/cues"

import { HealthImport } from "./health-import"
import { ImportList } from "./import-list"
import { NetworkReceive } from "./network-receive"
import { SettingRow, SettingsSection } from "./settings-layout"

/**
 * Phone steps from Apple Health (GET /api/sources): where they stand, how they are merged with the treadmill's so
 * no step counts twice, importing an export, the imports so far, and receiving from the network.
 */
export function HealthSection({ settings, save, offline }: { settings: Settings; save: (change: Partial<Settings>) => void; offline: boolean }) {
  const mergeId = useId()
  const sources = useQuery({ queryKey: qk.sources, queryFn: api.sources })
  const health = sources.data?.appleHealth

  return (
    <SettingsSection
      id="settings-health"
      title="Apple Health"
      description="Steps your iPhone or Watch counted away from the treadmill. A Mac cannot read Apple Health itself, so the steps come to Tread in an export."
    >
      <div className="flex items-center gap-3 px-4 py-4">
        <span aria-hidden className="flex size-9 shrink-0 items-center justify-center rounded-lg bg-source-phone/20 text-chart-4 dark:text-source-phone">
          <Smartphone className="size-4.5" />
        </span>
        <div className="min-w-0 flex-1">
          {!health ? (
            sources.isError ? (
              <p className="text-body">Could not load: {sources.error.message}</p>
            ) : (
              <div className="grid gap-1.5">
                <Skeleton className="h-4 w-48" />
                <Skeleton className="h-3.5 w-64" />
              </div>
            )
          ) : health.hasData ? (
            <>
              <p className="text-body">Phone steps are in</p>
              <p className="text-ui text-muted-foreground tabular-nums">
                {health.lastSampleAt && (
                  <>
                    Latest step from {formatDayShort(health.lastSampleAt)}, {formatTime(health.lastSampleAt)}
                  </>
                )}
                {health.lastImportAt && <LastImport at={health.lastImportAt} />}
              </p>
            </>
          ) : (
            <>
              <p className="text-body">No phone steps yet</p>
              <p className="text-ui text-muted-foreground">Import an export below and your days fill in with the walking you did away from the desk.</p>
            </>
          )}
        </div>
      </div>

      <SettingRow
        label="Counting steps both counted"
        labelId={mergeId}
        description="When the phone is in your pocket on the treadmill, both count the same steps."
        stacked
      >
        <RadioGroup aria-labelledby={mergeId} value={settings.mergeMode} onValueChange={(v) => (cue.tick(), save({ mergeMode: v as Settings["mergeMode"] }))} className="@2xl:grid-cols-2">
          <ChoiceCard
            value="smart"
            title="Smart (recommended)"
            description="Each minute counts once, taking whichever of the two counted more, so a phone in your pocket never doubles a walk."
          />
          <ChoiceCard value="sum" title="Add them up" description="The phone's and the treadmill's steps are added. Only right if your phone never comes on the treadmill." />
        </RadioGroup>
      </SettingRow>

      <SettingRow
        label="Import an export"
        description={
          <>
            On your iPhone, open Health, tap your picture, then <span className="text-foreground">Export All Health Data</span>. Send the file to this Mac with
            AirDrop and drop it here.
          </>
        }
        stacked
      >
        <HealthImport disabled={offline} />
      </SettingRow>

      {health && health.batches.length > 0 && (
        <SettingRow label="Imports" description="Removing one takes out exactly the steps it brought in." stacked>
          <ImportList batches={health.batches} disabled={offline} />
        </SettingRow>
      )}

      <SettingRow label="Receive from your phone" description="Instead of exporting by hand, a phone on the same Wi-Fi can send its steps." stacked>
        {health ? <NetworkReceive health={health} disabled={offline} /> : <Skeleton className="h-4 w-72" />}
      </SettingRow>
    </SettingsSection>
  )
}

function LastImport({ at }: { at: string }) {
  const now = useNow()
  return <> · imported {formatAgo(at, now)}</>
}
