import { useMutation, useQueryClient } from "@tanstack/react-query"
import { CloudOff, Pencil, ShieldCheck } from "lucide-react"
import { useEffect, useId, useRef, useState, type FormEvent, type KeyboardEvent, type ReactNode } from "react"
import { toast } from "sonner"

import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"
import { NumberField } from "@/components/ui/number-field"
import { FieldCaption } from "@/components/ui/section-label"
import { Skeleton } from "@/components/ui/skeleton"
import { StateDot } from "@/components/ui/state-dot"
import { takeCareWanted, useMaintenance, useMaintenanceActions, type MaintenanceActions } from "@/hooks/use-maintenance"
import { useTodayKey } from "@/hooks/use-now"
import { api } from "@/lib/api"
import type { MaintenanceResponse, SavedDevice } from "@/lib/api-types"
import { formatDayShort, plural, type Units } from "@/lib/format"
import { refreshAppState, type LiveState } from "@/lib/live-state"
import { qk } from "@/lib/query-keys"
import { cue } from "@/lib/sound/cues"
import { cn } from "@/lib/utils"

import { CareLog } from "./care-log"
import { CareLubrication } from "./care-lubrication"
import { dayWithYear, hoursValue, KM_PER_MILE, odometerDistance, shortDistance, spanWords } from "./care-words"

/**
 * Care of one treadmill: its odometer (its life so far, with what was walked before Tread, editable in place), the belt
 * lubrication on its way to the next one, the maintenance log, and the warranty. A treadmill Tread knows nothing about
 * yet reads as new, not broken: zero on the odometer, nothing logged, no purchase date. Everything that opens opens
 * downward, so nothing above it moves.
 */
export function CareCard({ deviceId, name, moving, units, offline }: { deviceId: number; name: string; moving: boolean; units: Units; offline: boolean }) {
  const query = useMaintenance(deviceId, moving)
  const actions = useMaintenanceActions(deviceId)
  const section = useRef<HTMLElement>(null)

  // Opened from a reminder on Today or in the menu bar: bring the card into view.
  useEffect(() => {
    if (takeCareWanted()) section.current?.scrollIntoView({ block: "start" })
  }, [])

  const m = query.data
  return (
    <section ref={section} id="care" aria-labelledby="devices-care" className="scroll-mt-6">
      <h2 id="devices-care" className="mb-2.5 flex min-w-0 items-baseline gap-2 text-title">
        Care
        <span className="truncate text-body font-normal text-muted-foreground">{name}</span>
      </h2>
      <div className="rounded-2xl border bg-card shadow-xs">
        {m ? (
          <CareBody m={m} units={units} actions={actions} disabled={offline} deviceId={deviceId} />
        ) : query.isError ? (
          <div className="flex items-center gap-3 p-5 text-ui text-muted-foreground">
            <CloudOff aria-hidden className="size-4 shrink-0" />
            <span className="min-w-0 flex-1">Care could not be loaded. {query.error.message}</span>
            <Button variant="outline" size="sm" onClick={() => void query.refetch()}>
              Try again
            </Button>
          </div>
        ) : (
          <CareSkeleton />
        )}
      </div>
    </section>
  )
}

function CareBody({ m, units, actions, disabled, deviceId }: { m: MaintenanceResponse; units: Units; actions: MaintenanceActions; disabled: boolean; deviceId: number }) {
  const lastLubricated = m.log.find((e) => e.kind === "lubrication")?.date ?? null
  return (
    <div className="grid divide-y divide-border/70">
      <Part>
        <Odometer m={m} units={units} actions={actions} disabled={disabled} />
      </Part>
      <Part>
        <CareLubrication deviceId={deviceId} lubrication={m.lubrication} lastLubricated={lastLubricated} units={units} actions={actions} disabled={disabled} />
      </Part>
      <Part label="Log">
        <CareLog log={m.log} units={units} actions={actions} disabled={disabled} />
      </Part>
      <Part>
        <Warranty warranty={m.warranty} deviceId={deviceId} disabled={disabled} />
      </Part>
    </div>
  )
}

function Part({ label, children }: { label?: string; children: ReactNode }) {
  return (
    <div className="px-5 py-4">
      {label && <h3 className="mb-1.5 text-body">{label}</h3>}
      {children}
    </div>
  )
}

// ---- the odometer --------------------------------------------------------------------------------------------

/**
 * The treadmill's life so far, large: distance and belt hours, and since when. Under them, what Tread recorded and
 * what was walked before it; "Before Tread" opens the two amounts in place, below the line.
 */
function Odometer({ m, units, actions, disabled }: { m: MaintenanceResponse; units: Units; actions: MaintenanceActions; disabled: boolean }) {
  const today = useTodayKey()
  const [editing, setEditing] = useState(false)
  const o = m.odometer
  const distance = odometerDistance(o.km, units)
  const hasBefore = o.beforeTread.km > 0 || o.beforeTread.beltHours > 0
  const firstYear = o.firstUse.slice(0, 4)
  return (
    <div className="grid gap-3">
      <dl className="grid grid-cols-[repeat(auto-fit,minmax(9.5rem,1fr))] gap-x-6 gap-y-4">
        <Big label="Distance" value={distance.value} unit={distance.unit} />
        <Big label="Belt time" value={hoursValue(o.beltHours)} unit="h" note={`${hoursValue(o.walkingHours)} h walking`} />
        <Big
          label="In use since"
          value={`${formatDayShort(o.firstUse)}${firstYear !== today.slice(0, 4) ? `, ${firstYear}` : ""}`}
          small
          note={o.firstUse >= today ? "today" : spanWords(daysFrom(o.firstUse, today))}
        />
      </dl>
      <div className="flex min-w-0 flex-wrap items-center gap-x-2 gap-y-1 text-ui text-muted-foreground tabular-nums">
        <span className="min-w-0">
          {o.recorded.km > 0 || o.recorded.beltHours > 0 ? `${shortDistance(o.recorded.km, units)} with Tread` : "No walks with Tread yet"}
          {hasBefore && ` · ${shortDistance(o.beforeTread.km, units)} and ${hoursValue(o.beforeTread.beltHours)} h before`}
        </span>
        {!editing && (
          <Button variant="ghost" size="xs" className="-my-1 text-muted-foreground" disabled={disabled} onClick={() => setEditing(true)} aria-label="Edit the use before Tread">
            <Pencil data-icon="inline-start" />
            {hasBefore ? "Before Tread" : "Add use before Tread"}
          </Button>
        )}
      </div>
      {editing && <BeforeTreadForm m={m} units={units} actions={actions} onDone={() => setEditing(false)} />}
    </div>
  )
}

function daysFrom(a: string, b: string): number {
  const [ay, am, ad] = a.split("-").map(Number)
  const [by, bm, bd] = b.split("-").map(Number)
  return Math.round((Date.UTC(by, bm - 1, bd) - Date.UTC(ay, am - 1, ad)) / 86_400_000)
}

function Big({ label, value, unit, note, small = false }: { label: string; value: string; unit?: string; note?: string; small?: boolean }) {
  return (
    <div className="min-w-0">
      <dt>
        <FieldCaption render="span">{label}</FieldCaption>
      </dt>
      <dd className={cn("mt-1 flex items-baseline gap-1.5 whitespace-nowrap tabular-nums", small ? "text-heading h-10 items-end pb-1" : "text-stat h-10")}>
        {value}
        {unit && <span className="text-body font-normal text-muted-foreground">{unit}</span>}
      </dd>
      <dd className="mt-0.5 h-4 truncate text-caption text-muted-foreground tabular-nums">{note}</dd>
    </div>
  )
}

/** The two amounts walked before Tread, entered once. Trot's imported walks are not in the odometer: say so here. */
function BeforeTreadForm({ m, units, actions, onDone }: { m: MaintenanceResponse; units: Units; actions: MaintenanceActions; onDone: () => void }) {
  const kmId = useId()
  const hoursId = useId()
  const imperial = units === "imperial"
  const shown = (km: number) => Math.round((imperial ? km / KM_PER_MILE : km) * 10) / 10
  const [km, setKm] = useState<number | null>(m.odometer.beforeTread.km ? shown(m.odometer.beforeTread.km) : null)
  const [hours, setHours] = useState<number | null>(m.odometer.beforeTread.beltHours || null)

  const submit = (event: FormEvent) => {
    event.preventDefault()
    const toKm = km === null ? null : Math.round((imperial ? km * KM_PER_MILE : km) * 100) / 100
    actions.odometer.mutate({ km: toKm, beltHours: hours }, { onSuccess: onDone })
  }
  const onKeyDown = (event: KeyboardEvent) => {
    if (event.key === "Escape") {
      event.stopPropagation()
      onDone()
    }
  }
  return (
    <form noValidate aria-label="Use before Tread" className="grid gap-2.5 rounded-lg border bg-card p-3 shadow-xs" onSubmit={submit} onKeyDown={onKeyDown}>
      <div className="grid grid-cols-[minmax(0,1fr)_minmax(0,1fr)] gap-2.5">
        <div className="grid min-w-0 gap-1">
          <label htmlFor={kmId} className="text-caption text-muted-foreground">
            Distance before Tread
          </label>
          <NumberField id={kmId} label="distance before Tread" value={km} onValueChange={setKm} min={0} max={imperial ? 621_371 : 1_000_000} step={1} largeStep={10} format={{ maximumFractionDigits: 1 }} unit={imperial ? "mi" : "km"} placeholder="0" className="w-full" />
        </div>
        <div className="grid min-w-0 gap-1">
          <label htmlFor={hoursId} className="text-caption text-muted-foreground">
            Belt hours before Tread
          </label>
          <NumberField id={hoursId} label="belt hours before Tread" value={hours} onValueChange={setHours} min={0} max={100_000} step={1} largeStep={10} format={{ maximumFractionDigits: 1 }} unit="h" placeholder="0" className="w-full" />
        </div>
      </div>
      <p className="text-caption text-pretty text-muted-foreground">Walks imported from Trot are not counted on the odometer: add them here.</p>
      <div className="flex justify-end gap-2">
        <Button type="button" variant="ghost" size="sm" onClick={onDone} aria-label="Cancel the use before Tread">
          Cancel
        </Button>
        <Button type="submit" size="sm" loading={actions.odometer.isPending} aria-label="Save the use before Tread">
          Save
        </Button>
      </div>
    </form>
  )
}

// ---- the warranty --------------------------------------------------------------------------------------------

/**
 * The warranty from the purchase date: bought, ends, time left, as a bar of the time used. In its last months a
 * quiet line says to report anything odd now. Without a purchase date it says what it would show and takes one in
 * place (the profile keeps it).
 */
function Warranty({ warranty: w, deviceId, disabled }: { warranty: MaintenanceResponse["warranty"]; deviceId: number; disabled: boolean }) {
  const [editing, setEditing] = useState(false)
  const totalDays = w ? Math.max(1, daysFrom(w.purchaseDate, w.endsOn)) : 1
  const used = w ? Math.min(1, Math.max(0, 1 - w.daysLeft / totalDays)) : 0
  return (
    <div className="grid gap-2.5">
      <div className="flex flex-wrap items-center gap-x-3 gap-y-1">
        <h3 className="flex items-center gap-2 text-body">
          <ShieldCheck aria-hidden className="size-4 text-muted-foreground" />
          Warranty
          {w && (
            <span className="flex items-center gap-1.5 text-ui text-muted-foreground tabular-nums">
              <StateDot tone={w.reminder ? "warning" : "neutral"} />
              {w.expired ? `Ended ${formatDayShort(w.endsOn)}` : `${spanWords(w.daysLeft)} left`}
            </span>
          )}
        </h3>
        {!editing && (
          <Button variant="ghost" size="xs" className="-mr-2 ml-auto text-muted-foreground" disabled={disabled} onClick={() => setEditing(true)} aria-label={w ? "Edit the purchase date" : "Add the purchase date"}>
            <Pencil data-icon="inline-start" />
            {w ? "Purchase date" : "Add purchase date"}
          </Button>
        )}
      </div>
      {w ? (
        <>
          <div
            role="meter"
            aria-label={`Warranty: ${w.expired ? "ended" : `${spanWords(w.daysLeft)} left`}`}
            aria-valuemin={0}
            aria-valuemax={100}
            aria-valuenow={Math.round(used * 100)}
            className="h-1.5 overflow-hidden rounded-full bg-muted"
          >
            <div className={cn("h-full rounded-full", w.expired ? "bg-muted-foreground/40" : w.reminder ? "bg-warning" : "bg-chart-2")} style={{ width: `${Math.max(2, used * 100)}%` }} />
          </div>
          <p className="text-ui text-muted-foreground tabular-nums">
            Bought {dayWithYear(w.purchaseDate)} · {plural(w.months, "month")} · {w.expired ? "ended" : "ends"} {dayWithYear(w.endsOn)}
          </p>
          {w.reminder && <p className="text-ui text-foreground">The warranty is in its last months: report anything odd to the seller now.</p>}
        </>
      ) : (
        <p className="text-ui text-muted-foreground">No purchase date yet. With it, Tread shows how long the warranty runs and reminds you before it ends.</p>
      )}
      {editing && <PurchaseForm warranty={w} deviceId={deviceId} onDone={() => setEditing(false)} />}
    </div>
  )
}

function PurchaseForm({ warranty: w, deviceId, onDone }: { warranty: MaintenanceResponse["warranty"]; deviceId: number; onDone: () => void }) {
  const today = useTodayKey()
  const queryClient = useQueryClient()
  const dateId = useId()
  const monthsId = useId()
  const [date, setDate] = useState(w?.purchaseDate ?? "")
  const [months, setMonths] = useState<number | null>(w?.months ?? 24)
  const validDate = date === "" || (/^\d{4}-\d{2}-\d{2}$/.test(date) && date <= today)
  const save = useMutation({
    mutationFn: () => api.saveProfile(deviceId, { purchaseDate: date || null, warrantyMonths: months }),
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
  return (
    <form
      noValidate
      aria-label="Purchase date"
      className="grid gap-2.5 rounded-lg border bg-card p-3 shadow-xs"
      onSubmit={(event) => {
        event.preventDefault()
        if (validDate && months !== null) save.mutate()
      }}
      onKeyDown={(event) => {
        if (event.key === "Escape") {
          event.stopPropagation()
          onDone()
        }
      }}
    >
      <div className="grid grid-cols-[minmax(0,1fr)_minmax(0,1fr)] gap-2.5">
        <div className="grid min-w-0 gap-1">
          <label htmlFor={dateId} className="text-caption text-muted-foreground">
            Bought on
          </label>
          <Input id={dateId} type="date" value={date} max={today} autoFocus onChange={(e) => setDate(e.target.value)} aria-invalid={!validDate || undefined} className="tabular-nums" />
        </div>
        <div className="grid min-w-0 gap-1">
          <label htmlFor={monthsId} className="text-caption text-muted-foreground">
            Warranty
          </label>
          <NumberField id={monthsId} label="warranty months" value={months} onValueChange={setMonths} min={0} max={240} step={1} largeStep={12} unit="months" className="w-full" />
        </div>
      </div>
      <div className="flex justify-end gap-2">
        <Button type="button" variant="ghost" size="sm" onClick={onDone} aria-label="Cancel the purchase date">
          Cancel
        </Button>
        <Button type="submit" size="sm" disabled={!validDate || months === null} loading={save.isPending} aria-label="Save the purchase date">
          Save
        </Button>
      </div>
    </form>
  )
}

function CareSkeleton() {
  return (
    <div className="grid gap-5 p-5" aria-busy>
      <div className="grid grid-cols-3 gap-6">
        {[0, 1, 2].map((i) => (
          <div key={i} className="grid gap-2">
            <Skeleton className="h-3 w-16" />
            <Skeleton className="h-9 w-28" />
          </div>
        ))}
      </div>
      <Skeleton className="h-4 w-56" />
      <Skeleton className="h-1.5 w-full" />
      <Skeleton className="h-1.5 w-full" />
    </div>
  )
}

/**
 * The Care card for the treadmill that matters now: the connected one, else the one connected last. Nothing while no
 * treadmill is known.
 */
export function CareSection({ live, saved, units }: { live: LiveState; saved: SavedDevice[] | null; units: Units }) {
  const connected = live.app?.connection.phase === "connected" ? live.app.connection.device : null
  const device = connected ?? [...(saved ?? [])].sort((a, b) => (b.lastConnectedAt ?? "").localeCompare(a.lastConnectedAt ?? ""))[0] ?? null
  if (!device) return null
  const moving = !!connected && (live.app?.telemetry?.speedKmh ?? 0) > 0
  return <CareCard key={device.id} deviceId={device.id} name={device.name} moving={moving} units={units} offline={live.offline} />
}
