import { useMutation, useQueryClient } from "@tanstack/react-query"
import { Check, Droplet, Info, Pencil } from "lucide-react"
import { useId, useState } from "react"
import { toast } from "sonner"

import { Button } from "@/components/ui/button"
import { NumberField } from "@/components/ui/number-field"
import { StateDot } from "@/components/ui/state-dot"
import { useDeviceProfile } from "@/hooks/use-device-profile"
import { useTodayKey } from "@/hooks/use-now"
import type { MaintenanceActions } from "@/hooks/use-maintenance"
import { api } from "@/lib/api"
import type { MaintenanceResponse } from "@/lib/api-types"
import { addDaysToKey } from "@/lib/dates"
import { formatDayShort, plural, type Units } from "@/lib/format"
import { refreshAppState } from "@/lib/live-state"
import { qk } from "@/lib/query-keys"
import { cue } from "@/lib/sound/cues"
import { cn } from "@/lib/utils"

import { KM_PER_MILE, STATE_WORDS, shortDistance } from "./care-words"

type Lubrication = MaintenanceResponse["lubrication"]

/**
 * Where the belt's lubrication stands: its state beside the title, then the way to the next one by distance and by
 * time, whichever is nearer first, each as a bar of the interval used, and the driver's advice. One action: "I
 * lubricated it" logs today with one click (Undo in the toast; the log below edits it). Every line has its place
 * whatever the state, so a state change only changes words and bar lengths.
 */
export function CareLubrication({
  deviceId,
  lubrication: l,
  lastLubricated,
  units,
  actions,
  disabled,
}: {
  deviceId: number
  lubrication: Lubrication
  /** The day of the latest lubrication in the log, if any. */
  lastLubricated: string | null
  units: Units
  actions: MaintenanceActions
  disabled: boolean
}) {
  const today = useTodayKey()
  const [editing, setEditing] = useState(false)
  const state = STATE_WORDS[l.state]
  const doneToday = lastLubricated === today
  const kmUsed = l.kmSince / l.intervalKm
  // The time interval in days: from the last one to its due day (about 3 months).
  const periodDays = Math.max(1, l.daysUntilDue + daysBetween(l.since, today))
  const timeUsed = (periodDays - l.daysUntilDue) / periodDays
  const byKm = (
    <Bar
      key="km"
      label="Distance"
      used={kmUsed}
      detail={`${shortDistance(l.kmSince, units)} of ${shortDistance(l.intervalKm, units)}`}
      left={l.kmUntilDue >= 0 ? `${shortDistance(l.kmUntilDue, units)} to go` : `${shortDistance(-l.kmUntilDue, units)} past`}
    />
  )
  const byTime = (
    <Bar
      key="time"
      label="Time"
      used={timeUsed}
      detail={`${plural(Math.max(0, periodDays - l.daysUntilDue), "day")} of ${periodDays}`}
      left={l.daysUntilDue > 0 ? `by ${formatDayShort(l.dueBy)}` : l.daysUntilDue === 0 ? "today" : `${plural(-l.daysUntilDue, "day")} late`}
    />
  )

  return (
    <div className="grid gap-3">
      <div className="flex flex-wrap items-center gap-x-3 gap-y-2">
        <div className="min-w-0 flex-[1_1_14rem]">
          <h3 className="flex items-center gap-2 text-body">
            Belt lubrication
            <span className="flex items-center gap-1.5 text-ui text-muted-foreground">
              <StateDot tone={state.tone} />
              {state.label}
            </span>
          </h3>
          <p className="mt-0.5 flex min-w-0 items-center gap-1 text-ui text-muted-foreground tabular-nums">
            {/* The interval first, with its pencil right after it: the day of the last one changes when it is logged,
             * and words before the pencil would move it. The distance is the profile's (the 3 months are the app's):
             * changed in place, below; the pencil's place is kept while the form is open. */}
            <span className="shrink-0">Every {shortDistance(l.intervalKm, units)} or 3 months</span>
            <Button
              variant="ghost"
              size="icon-xs"
              className={cn("-my-1 shrink-0 text-muted-foreground", editing && "invisible")}
              disabled={disabled || editing}
              onClick={() => setEditing(true)}
              aria-label="Change how often to lubricate"
              title="Change how often"
            >
              <Pencil aria-hidden />
            </Button>
            <span className="min-w-0 truncate">
              · {l.neverLogged ? `not logged yet: counted from ${formatDayShort(l.since)}` : `last done ${formatDayShort(l.since)}`}
            </span>
          </p>
        </div>
        <Button
          variant={l.state === "due" || l.state === "overdue" ? "default" : "outline"}
          className="min-w-38"
          disabled={disabled || doneToday}
          loading={actions.add.isPending && actions.add.variables?.undoable === true}
          onClick={actions.lubricated}
        >
          {doneToday ? <Check aria-hidden /> : <Droplet aria-hidden />}
          {doneToday ? "Done today" : "I lubricated it"}
        </Button>
      </div>

      {editing && <IntervalForm deviceId={deviceId} intervalKm={l.intervalKm} units={units} onDone={() => setEditing(false)} />}

      <div className="grid gap-2.5">{kmUsed >= timeUsed ? [byKm, byTime] : [byTime, byKm]}</div>

      {l.advice && (
        <p className="flex items-start gap-2 text-ui text-muted-foreground">
          <Info aria-hidden className="mt-0.5 size-3.5 shrink-0" />
          <span className="min-w-0 text-pretty">{l.advice}</span>
        </p>
      )}
    </div>
  )
}

function daysBetween(a: string, b: string): number {
  let n = 0
  // Day keys are local: count by calendar days, which DST cannot skew.
  for (let d = a; d < b && n < 4000; d = addDaysToKey(d, 1)) n++
  return n
}

/** One way to the next lubrication: the share of the interval used, what that is, and what is left. */
function Bar({ label, used, detail, left }: { label: string; used: number; detail: string; left: string }) {
  const tone = used >= 1 ? "bg-warning" : used >= 0.9 ? "bg-warning/80" : "bg-chart-2"
  return (
    <div className="grid grid-cols-[4.5rem_minmax(0,1fr)] items-center gap-x-3 gap-y-1 @md:grid-cols-[4.5rem_minmax(0,1fr)_minmax(0,14rem)]">
      <span className="text-ui text-muted-foreground">{label}</span>
      <div
        role="meter"
        aria-label={`${label}: ${detail}, ${left}`}
        aria-valuemin={0}
        aria-valuemax={100}
        aria-valuenow={Math.round(Math.min(1, Math.max(0, used)) * 100)}
        className="h-1.5 overflow-hidden rounded-full bg-muted"
      >
        <div className={cn("h-full rounded-full transition-[width] duration-300", tone)} style={{ width: `${Math.min(100, Math.max(2, used * 100))}%` }} />
      </div>
      <span className="col-start-2 truncate text-ui tabular-nums @md:col-start-3 @md:text-right">
        {detail} <span className="text-muted-foreground">· {left}</span>
      </span>
    </div>
  )
}

/**
 * How often the belt wants lubricating, by distance: the user's own, or back to the treadmill's (the driver's, from
 * its manual, or 200 km). The 3 months are the app's rule and are not set here. Saved to the profile.
 */
function IntervalForm({ deviceId, intervalKm, units, onDone }: { deviceId: number; intervalKm: number; units: Units; onDone: () => void }) {
  const id = useId()
  const queryClient = useQueryClient()
  const profile = useDeviceProfile(deviceId).data
  const imperial = units === "imperial"
  const shown = (km: number) => Math.round((imperial ? km / KM_PER_MILE : km) * 10) / 10
  const [value, setValue] = useState<number | null>(shown(intervalKm))
  const own = profile?.driverProfile?.lubricationIntervalKm ?? 200
  const userSet = profile?.sources.lubricationIntervalKm === "user"
  const save = useMutation({
    mutationFn: (km: number | null) => api.saveProfile(deviceId, { lubricationIntervalKm: km }),
    onSuccess: () => {
      cue.done()
      onDone()
    },
    onError: (error) => toast.error(error.message),
    onSettled: () => {
      void queryClient.invalidateQueries({ queryKey: qk.maintenance(deviceId) })
      void queryClient.invalidateQueries({ queryKey: qk.profile(deviceId) })
      void refreshAppState()
    },
  })
  const toKm = (v: number) => Math.round((imperial ? v * KM_PER_MILE : v) * 10) / 10
  const valid = value !== null && toKm(value) >= 10 && toKm(value) <= 10_000
  return (
    <form
      noValidate
      aria-label="How often to lubricate"
      className="grid gap-2.5 rounded-lg border bg-card p-3 shadow-xs"
      onSubmit={(event) => {
        event.preventDefault()
        if (valid) save.mutate(toKm(value!))
      }}
      onKeyDown={(event) => {
        if (event.key === "Escape") {
          event.stopPropagation()
          onDone()
        }
      }}
    >
      <div className="grid min-w-0 gap-1">
        <label htmlFor={id} className="text-caption text-muted-foreground">
          Lubricate every
        </label>
        <NumberField
          id={id}
          label="lubrication interval"
          value={value}
          onValueChange={setValue}
          min={imperial ? 6 : 10}
          max={imperial ? 6_213 : 10_000}
          step={10}
          largeStep={50}
          format={{ maximumFractionDigits: 1 }}
          unit={imperial ? "mi" : "km"}
          className="w-full max-w-56"
        />
      </div>
      <p className="text-caption text-pretty text-muted-foreground">Or after 3 months, whichever comes first. The treadmill&rsquo;s own: {shortDistance(own, units)}.</p>
      <div className="flex flex-wrap justify-end gap-2">
        {userSet && (
          <Button type="button" variant="ghost" size="sm" className="mr-auto" disabled={save.isPending} onClick={() => save.mutate(null)}>
            Use the treadmill&rsquo;s own
          </Button>
        )}
        <Button type="button" variant="ghost" size="sm" onClick={onDone} aria-label="Cancel the interval">
          Cancel
        </Button>
        <Button type="submit" size="sm" disabled={!valid} loading={save.isPending} aria-label="Save the interval">
          Save
        </Button>
      </div>
    </form>
  )
}
