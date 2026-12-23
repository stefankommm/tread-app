import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"
import { ChevronRight, Trash2, TriangleRight } from "lucide-react"
import { useState } from "react"
import { Bar, ComposedChart, Line, Tooltip, XAxis, YAxis } from "recharts"
import { toast } from "sonner"

import { AlertDialog, AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogMedia, AlertDialogPopup, AlertDialogTitle } from "@/components/ui/alert-dialog"
import { Button } from "@/components/ui/button"
import { ChartContainer, type ChartConfig } from "@/components/ui/chart"
import { Collapsible, CollapsiblePanel, CollapsibleTrigger } from "@/components/ui/collapsible"
import { Skeleton } from "@/components/ui/skeleton"
import { StateDot } from "@/components/ui/state-dot"
import { Textarea } from "@/components/ui/textarea"
import { energyNote } from "@/components/walk/incline-words"
import { ReconnectedNote } from "@/components/walk/reconnected-note"
import { beltTimeNote } from "@/components/walk/walk-time"
import { api } from "@/lib/api"
import type { MinutePoint, SessionSummary } from "@/lib/api-types"
import { applyEventHover } from "@/lib/event-hover"
import { formatDistance, formatDuration, formatEnergy, formatPace, formatSpeed, formatSteps, formatTime, type Units } from "@/lib/format"
import { qk } from "@/lib/query-keys"
import { cue } from "@/lib/sound/cues"
import { cn } from "@/lib/utils"

import { speedBand } from "./speed-bands"

/**
 * One treadmill walk in the day panel: a row that unfolds into the walk minute by minute (speed as a line over the
 * steps of each minute), its note, and Delete. The row gives the time walked; the unfolded walk adds the belt time
 * when the belt also ran with nobody on it. A walk still being recorded can be looked at but not changed.
 */
export function SessionItem({
  session,
  open,
  units,
  onOpenChange,
}: {
  session: SessionSummary
  open: boolean
  units: Units
  onOpenChange: (open: boolean) => void
}) {
  const hoverId = `session-${session.id}`
  return (
    <Collapsible open={open} onOpenChange={onOpenChange}>
      <div
        data-event-id={hoverId}
        onPointerEnter={() => applyEventHover(document.body, hoverId)}
        onPointerLeave={() => applyEventHover(document.body, null)}
        className={cn("-mx-2 rounded-lg transition-colors data-[event-hovered]:bg-muted/60", open && "bg-muted/45 dark:bg-muted/30")}
      >
        <CollapsibleTrigger className="group flex w-full items-start gap-2.5 rounded-lg px-2 py-2 text-left outline-none hover:bg-muted/50 focus-ring-inset">
          {/* One 8px slot for either mark, so a walk under way starts its text where the finished ones do. */}
          <span aria-hidden className="mt-[5px] flex size-2 shrink-0 items-center justify-center">
            {session.live ? <StateDot tone="live" pulse /> : <span className={cn("size-2 rounded-full", speedBand(session.avgSpeedKmh).bg)} />}
          </span>
          <span className="flex min-w-0 flex-1 flex-col gap-0.5">
            <span className="flex items-baseline justify-between gap-2 text-body tabular-nums">
              <span>
                {formatTime(session.startedAt)}–{session.live ? "now" : formatTime(session.endedAt)}
              </span>
              <span className="whitespace-nowrap">
                {session.stepsEstimated && (
                  <span className="mr-0.5 text-muted-foreground" title="Worked out from distance">
                    ≈
                  </span>
                )}
                {formatSteps(session.steps)}
                <span className="ml-1 text-ui text-muted-foreground">steps</span>
              </span>
            </span>
            <span className="truncate text-ui text-muted-foreground tabular-nums">
              {formatDuration(session.walkingSeconds)} walked · {formatDistance(session.distanceKm, units)} · {formatSpeed(session.avgSpeedKmh, units)}
            </span>
            {/* Its own line: the panel is too narrow to give it room beside the times without cutting it short. */}
            <ReconnectedNote count={session.interruptions} className="self-start" />
            {session.note && !open && <span className="truncate text-ui text-subtle-foreground italic">{session.note}</span>}
          </span>
          <ChevronRight aria-hidden className="mt-1 size-4 shrink-0 text-muted-foreground transition-transform duration-200 group-data-[panel-open]:rotate-90 motion-reduce:transition-none" />
        </CollapsibleTrigger>
        <CollapsiblePanel>
          <SessionDetailBody session={session} units={units} onDeleted={() => onOpenChange(false)} />
        </CollapsiblePanel>
      </div>
    </Collapsible>
  )
}

function SessionDetailBody({ session, units, onDeleted }: { session: SessionSummary; units: Units; onDeleted: () => void }) {
  const detail = useQuery({
    queryKey: qk.session(session.id),
    queryFn: () => api.session(session.id),
    refetchInterval: session.live ? 15_000 : false,
  })
  const belt = beltTimeNote(session)
  return (
    <div className="grid grid-cols-[minmax(0,1fr)] gap-3 px-2 pt-1 pb-3">
      {detail.data ? <MinuteChart minutes={detail.data.minutes} units={units} /> : <Skeleton className="h-24 w-full" />}
      <dl className="grid grid-cols-3 gap-2 text-ui tabular-nums">
        <Fact label="Fastest" value={formatSpeed(session.maxSpeedKmh, units)} />
        <Fact label="Pace" value={formatPace(session.avgSpeedKmh, units)} />
        {/* A treadmill that reports no energy leaves it at zero: no figure rather than "0 kcal". */}
        {session.energyKcal > 0 && <Fact label="Energy" value={formatEnergy(session.energyKcal)} />}
      </dl>
      {/* Tread's energy is the number; when the treadmill counted otherwise (an incline), it says so, once. */}
      {session.energyKcal > 0 && energyNote(session) && (
        <p className="-mt-1 flex items-start gap-1.5 text-caption text-pretty text-muted-foreground tabular-nums">
          <TriangleRight aria-hidden className="mt-0.5 size-3 shrink-0" />
          {energyNote(session)}
        </p>
      )}
      <p className="text-caption text-muted-foreground tabular-nums">
        On {session.deviceName}
        {belt && <> · {belt}</>}
      </p>
      {session.live ? (
        <p className="flex items-center gap-2 text-ui text-muted-foreground">
          <StateDot tone="live" pulse />
          Being recorded. You can add a note once the walk ends.
        </p>
      ) : (
        <>
          <NoteField key={`${session.id}:${session.note ?? ""}`} session={session} />
          <DeleteWalk session={session} onDeleted={onDeleted} />
        </>
      )}
    </div>
  )
}

function Fact({ label, value }: { label: string; value: string }) {
  return (
    <div className="min-w-0">
      <dt className="text-caption text-muted-foreground">{label}</dt>
      <dd className="truncate">{value}</dd>
    </div>
  )
}

const MINUTE_CONFIG = {
  steps: { label: "Steps", color: "var(--source-treadmill)" },
  speed: { label: "Speed", color: "var(--foreground)" },
} satisfies ChartConfig

type MinuteRow = { label: string; steps: number; speed: number }

/** The walk minute by minute: the steps of each minute as soft bars, the speed as a line over them. */
function MinuteChart({ minutes, units }: { minutes: MinutePoint[]; units: Units }) {
  const rows: MinuteRow[] = minutes.map((m) => ({ label: formatTime(m.time), steps: m.steps, speed: m.avgSpeedKmh }))
  const speeds = rows.map((r) => r.speed)
  const low = Math.max(0, Math.min(...speeds) - 0.6)
  const high = Math.max(...speeds) + 0.3
  return (
    <ChartContainer config={MINUTE_CONFIG} className="aspect-auto h-24 w-full" role="img" aria-label="Speed and steps, minute by minute">
      <ComposedChart data={rows} margin={{ top: 4, right: 0, bottom: 0, left: 0 }} barCategoryGap={0.5}>
        <XAxis dataKey="label" tickLine={false} axisLine={false} interval="preserveStartEnd" minTickGap={40} tickMargin={6} className="text-micro tabular-nums" />
        <YAxis yAxisId="steps" hide domain={[0, (max: number) => max * 1.6]} />
        <YAxis yAxisId="speed" hide domain={[low, high]} />
        <Tooltip cursor={{ fill: "var(--muted)", opacity: 0.7 }} isAnimationActive={false} content={<MinuteTip units={units} />} />
        <Bar yAxisId="steps" dataKey="steps" fill="var(--color-steps)" fillOpacity={0.35} isAnimationActive={false} radius={[1.5, 1.5, 0, 0]} />
        <Line yAxisId="speed" dataKey="speed" type="monotone" stroke="var(--primary)" strokeWidth={1.75} dot={false} isAnimationActive={false} />
      </ComposedChart>
    </ChartContainer>
  )
}

function MinuteTip({ active, payload, units }: { active?: boolean; payload?: { payload: MinuteRow }[]; units: Units }) {
  const row = payload?.[0]?.payload
  if (!active || !row) return null
  return (
    <div className="rounded-lg border border-border/60 bg-popover px-2.5 py-1.5 text-ui shadow-floating-md tabular-nums">
      <span className="font-medium">{row.label}</span>
      <span className="text-muted-foreground">
        {" "}
        · {formatSpeed(row.speed, units)} · {formatSteps(row.steps)} steps
      </span>
    </div>
  )
}

/** The walk's note, saved when the field is left (or ⌘↵). An emptied field removes the note. */
function NoteField({ session }: { session: SessionSummary }) {
  const queryClient = useQueryClient()
  const [draft, setDraft] = useState(session.note ?? "")
  const save = useMutation({
    mutationFn: (note: string | null) => api.updateSession(session.id, { note }),
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: qk.history }),
    onError: (error) => toast.error(error.message),
  })
  const commit = () => {
    const note = draft.trim() || null
    if (note !== session.note) save.mutate(note)
  }
  return (
    <label className="grid gap-1.5">
      <span className="flex items-baseline justify-between text-caption text-muted-foreground">
        Note
        {save.isPending && <span>Saving…</span>}
      </span>
      <Textarea
        value={draft}
        maxLength={500}
        placeholder="How did it feel? Watching something?"
        onChange={(e) => setDraft(e.target.value)}
        onBlur={commit}
        onKeyDown={(e) => {
          if (e.key === "Enter" && (e.metaKey || e.ctrlKey)) e.currentTarget.blur()
          if (e.key === "Escape") {
            setDraft(session.note ?? "")
            e.stopPropagation()
          }
        }}
        className="min-h-14 bg-background select-text"
      />
    </label>
  )
}

function DeleteWalk({ session, onDeleted }: { session: SessionSummary; onDeleted: () => void }) {
  const queryClient = useQueryClient()
  const [asking, setAsking] = useState(false)
  const remove = useMutation({
    mutationFn: () => api.deleteSession(session.id),
    onSuccess: () => {
      setAsking(false)
      onDeleted()
      toast.success("Walk deleted")
      cue.toggle(false)
      // The walk is gone: the rest of the history refreshes, its own query is not asked again (a 404).
      const gone = qk.session(session.id)
      void queryClient.invalidateQueries({ queryKey: qk.history, predicate: (q) => !(q.queryKey[1] === gone[1] && q.queryKey[2] === gone[2]) })
    },
    onError: (error) => toast.error(error.message),
  })
  return (
    <>
      <Button variant="ghost-destructive" size="sm" className="-ml-2 justify-self-start" onClick={() => setAsking(true)}>
        <Trash2 data-icon="inline-start" />
        Delete walk
      </Button>
      <AlertDialog open={asking} onOpenChange={setAsking}>
        <AlertDialogPopup>
          <AlertDialogHeader>
            <AlertDialogMedia>
              <Trash2 className="text-destructive" />
            </AlertDialogMedia>
            <AlertDialogTitle>Delete this walk?</AlertDialogTitle>
            <AlertDialogDescription>
              The walk from {formatTime(session.startedAt)} to {formatTime(session.endedAt)} and its {formatSteps(session.steps)} steps leave your
              history and the day&apos;s total. This cannot be undone.
            </AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <Button variant="ghost" onClick={() => setAsking(false)}>
              Keep it
            </Button>
            <Button variant="danger" loading={remove.isPending} onClick={() => remove.mutate()}>
              Delete walk
            </Button>
          </AlertDialogFooter>
        </AlertDialogPopup>
      </AlertDialog>
    </>
  )
}
