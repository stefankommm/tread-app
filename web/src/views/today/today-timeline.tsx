import { useQuery } from "@tanstack/react-query"
import { Footprints } from "lucide-react"

import { EmptyState } from "@/components/ui/empty-state"
import { Skeleton } from "@/components/ui/skeleton"
import { HourStrip } from "@/components/walk/hour-strip"
import { SessionRow } from "@/components/walk/session-row"
import { SOURCES } from "@/components/walk/sources"
import { api } from "@/lib/api"
import type { AppState, SessionSummary } from "@/lib/api-types"
import { plural, type Units } from "@/lib/format"
import { qk } from "@/lib/query-keys"
import { cn } from "@/lib/utils"

/**
 * Today hour by hour (treadmill under phone, the hour under way marked) and today's walks. The day comes from
 * GET /api/days/{today}, refetched often while a walk is open so the strip keeps up.
 */
export function TodayTimeline({ app, units }: { app: AppState | null; units: Units }) {
  const date = app?.today.date
  const walking = !!app?.session
  const detail = useQuery({
    queryKey: qk.day(date ?? ""),
    queryFn: () => api.day(date!),
    enabled: !!date,
    refetchInterval: walking ? 10_000 : 60_000,
    placeholderData: (previous) => previous,
  })
  const hour = app ? new Date(app.now).getHours() : undefined
  const sessions = withLiveWalk(detail.data?.sessions ?? [], app)

  return (
    <div className="grid gap-4 @3xl:grid-cols-[minmax(0,1fr)_minmax(0,1fr)] @3xl:gap-6">
      <section aria-labelledby="today-hours" className="rounded-xl border bg-card p-4 shadow-xs">
        <header className="mb-4 flex items-baseline justify-between gap-3">
          <h2 id="today-hours" className="text-title">
            Through the day
          </h2>
          <ul className="flex items-center gap-3 text-caption text-muted-foreground">
            {(["treadmill", "apple-health"] as const).map((s) => (
              <li key={s} className="flex items-center gap-1.5">
                <span aria-hidden className={cn("size-2 rounded-full", SOURCES[s].dot)} />
                {SOURCES[s].label}
              </li>
            ))}
          </ul>
        </header>
        {detail.data ? (
          <HourStrip hours={detail.data.hours} split currentHour={hour} labels className="h-28" aria-label="Steps per hour today" />
        ) : (
          <Skeleton className="h-28 w-full" />
        )}
      </section>

      <section aria-labelledby="today-walks" className="rounded-xl border bg-card p-4 pb-2 shadow-xs">
        <header className="mb-1 flex items-baseline justify-between gap-3">
          <h2 id="today-walks" className="text-title">
            Walks today
          </h2>
          {sessions.length > 0 && <span className="text-ui text-muted-foreground tabular-nums">{plural(sessions.length, "walk")}</span>}
        </header>
        {!detail.data ? (
          <div className="grid gap-3 py-2">
            <Skeleton className="h-5 w-full" />
            <Skeleton className="h-5 w-4/5" />
          </div>
        ) : sessions.length === 0 ? (
          <EmptyState
            icon={<Footprints />}
            title="No walks yet today"
            description={app?.connection.phase === "connected" ? "Press Start walking, or Space, when you step on." : "Walks on the treadmill show up here."}
            className="py-6"
          />
        ) : (
          <div className="flex flex-col divide-y divide-border/70">
            {[...sessions].reverse().map((s) => (
              <SessionRow key={s.id} session={s} units={units} />
            ))}
          </div>
        )}
      </section>
    </div>
  )
}

/**
 * Today's walks with the one under way kept as current as the card above it: the day is refetched every 10 s, but the
 * live state has the walk's numbers every second. A walk that just started is shown before the day knows it.
 */
function withLiveWalk(sessions: SessionSummary[], app: AppState | null): SessionSummary[] {
  const live = app?.session
  if (!app || !live) return sessions
  // The live walk has every figure a finished one has (and its speed trail, which a row ignores).
  const current = { ...live, endedAt: app.now, live: true }
  if (sessions.some((s) => s.id === live.id)) return sessions.map((s) => (s.id === live.id ? { ...s, ...current } : s))
  const device = app.connection.device
  return [...sessions, { ...current, deviceId: device?.id ?? 0, deviceName: device?.name ?? "", stepsEstimated: device ? !device.capabilities.reportsSteps : false, note: null }]
}
