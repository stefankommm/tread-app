import { CloudOff } from "lucide-react"

import { PageFrame, PageHeader } from "@/components/page-frame"
import { Button } from "@/components/ui/button"
import { EmptyState } from "@/components/ui/empty-state"
import { Skeleton } from "@/components/ui/skeleton"
import { useSaveSettings, useSettings } from "@/hooks/use-settings"
import type { Settings } from "@/lib/api-types"
import { useAppState } from "@/lib/live-state"

import { AppSection } from "./app-section"
import { GoalsSection } from "./goals-section"
import { HealthSection } from "./health-section"
import { SoundSection } from "./sound-section"
import { TrotSection } from "./trot-section"
import { WalkingSection } from "./walking-section"

/**
 * The goal, walking, appearance, sound, Apple Health and, when it is on this Mac, Trot. There is no Save button: each change is sent at once and shown
 * before the app answers; if the app refuses, the old value comes back with the reason as a toast (useSaveSettings).
 */
export function SettingsView() {
  const live = useAppState()
  const settings = useSettings()
  const saveSettings = useSaveSettings()
  const save = (change: Partial<Settings>) => saveSettings.mutate(change)
  const s = settings.data

  return (
    <PageFrame header={<PageHeader title="Settings" />} bodyClassName="@container">
      {settings.isError && !s ? (
        <EmptyState
          size="lg"
          className="h-full"
          icon={<CloudOff />}
          title="Settings could not be loaded"
          description={settings.error.message}
          action={
            <Button variant="outline" onClick={() => void settings.refetch()}>
              Try again
            </Button>
          }
        />
      ) : !s ? (
        <div className="mx-auto grid w-full max-w-5xl gap-10 px-6 py-8">
          {[0, 1].map((i) => (
            <div key={i} className="grid gap-3 @4xl:grid-cols-[15rem_minmax(0,1fr)] @4xl:gap-x-10">
              <div className="grid content-start gap-2">
                <Skeleton className="h-4 w-24" />
                <Skeleton className="h-3.5 w-48" />
              </div>
              <Skeleton className="h-40 w-full rounded-xl" />
            </div>
          ))}
        </div>
      ) : (
        // `inert` while the app is not answering: a change could not be saved, so none can be made.
        <div inert={live.offline} className={live.offline ? "opacity-60 transition-opacity" : "transition-opacity"}>
          <div className="mx-auto grid w-full max-w-5xl gap-10 px-6 py-8 pb-28">
            <GoalsSection settings={s} save={save} live={live} />
            <WalkingSection settings={s} save={save} live={live} />
            <AppSection settings={s} save={save} live={live} />
            <SoundSection />
            <HealthSection settings={s} save={save} offline={live.offline} />
            <TrotSection live={live} />
          </div>
        </div>
      )}
    </PageFrame>
  )
}
