import { Plus, RotateCcw, X } from "lucide-react"
import { useId, useState, type FormEvent, type ReactNode } from "react"

import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"
import { NumberField } from "@/components/ui/number-field"
import { Sheet, SheetContent, SheetDescription, SheetFooter, SheetHeader, SheetTitle } from "@/components/ui/sheet"
import { Skeleton } from "@/components/ui/skeleton"
import { ToggleGroup, ToggleGroupItem } from "@/components/ui/toggle-group"
import { formatIncline } from "@/components/walk/incline-words"
import { useDeviceProfile, useSaveProfile } from "@/hooks/use-device-profile"
import type { DeviceProfile, DeviceProfileSummary, DeviceProfileUpdate, DeviceSpec, InclineAdjustment } from "@/lib/api-types"

import { PhotoStage } from "./profile-photo"
import { sourceWords } from "./profile-words"

/**
 * Editing a treadmill's profile, in a sheet so nothing on the page moves: its photo (applies at once), and the
 * values the API lets the user override (DeviceProfileUpdate): the product's name and page, the incline, the
 * specifications. Each field the user changed can go back to the treadmill's own value (sent as null); where a value
 * comes from is said quietly under it. Save sends only what changed.
 */
export function ProfileSheet({
  deviceId,
  name,
  summary,
  open,
  onOpenChange,
}: {
  deviceId: number
  name: string
  summary: DeviceProfileSummary
  open: boolean
  onOpenChange: (open: boolean) => void
}) {
  const profile = useDeviceProfile(open ? deviceId : null)
  return (
    <Sheet open={open} onOpenChange={onOpenChange}>
      <SheetContent side="right" className="sm:max-w-md">
        <SheetHeader>
          <SheetTitle>Edit {name}</SheetTitle>
          <SheetDescription>What Tread knows about this treadmill.</SheetDescription>
        </SheetHeader>
        {profile.data ? (
          // A fresh form for each version of the fields it edits, so a saved change is the new starting point. Not the
          // whole profile: a photo sent from this sheet (or the incline flipped) changes it too, and would wipe what
          // was typed.
          <ProfileForm key={formKey(profile.data)} profile={profile.data} name={name} summary={summary} onDone={() => onOpenChange(false)} />
        ) : profile.isError ? (
          <div className="min-h-0 flex-1 border-t px-5 py-4 text-body text-destructive">{profile.error.message}</div>
        ) : (
          <div className="grid min-h-0 flex-1 content-start gap-5 border-t px-5 py-4" aria-busy>
            <Skeleton className="aspect-[2/1] w-full rounded-xl" />
            <Skeleton className="h-8 w-full" />
            <Skeleton className="h-8 w-full" />
            <Skeleton className="h-24 w-full" />
          </div>
        )}
      </SheetContent>
    </Sheet>
  )
}

function formKey(p: DeviceProfile): string {
  return JSON.stringify([p.deviceId, p.productName, p.productUrl, p.inclineAdjustment, p.maxInclinePercent, p.specs, p.sources])
}

type Row = DeviceSpec & { key: number }

const ADJUSTMENTS: { value: InclineAdjustment; label: string }[] = [
  { value: "none", label: "Flat" },
  { value: "manual", label: "By hand" },
  { value: "motorised", label: "Motorised" },
]

function ProfileForm({ profile, name, summary, onDone }: { profile: DeviceProfile; name: string; summary: DeviceProfileSummary; onDone: () => void }) {
  const save = useSaveProfile(profile.deviceId)
  const driver = profile.driverProfile
  const own = profile.sources
  const ids = { name: useId(), url: useId(), adjustment: useId(), max: useId() }

  // Each field's draft; `reset` means "back to the treadmill's own value" (sent as null).
  const [productName, setProductName] = useState({ value: profile.productName, reset: false })
  const [productUrl, setProductUrl] = useState(profile.productUrl ?? "")
  const [adjustment, setAdjustment] = useState({ value: profile.inclineAdjustment, reset: false })
  const [maxIncline, setMaxIncline] = useState({ value: profile.maxInclinePercent, reset: false })
  const [specs, setSpecs] = useState({ rows: profile.specs.map((s, key) => ({ ...s, key })), reset: false })
  const [nextKey, setNextKey] = useState(profile.specs.length)
  const [error, setError] = useState<string | null>(null)

  const change = (): DeviceProfileUpdate => {
    const out: DeviceProfileUpdate = {}
    if (productName.reset) out.productName = null
    else if (productName.value.trim() !== profile.productName) out.productName = productName.value.trim() || null
    const url = productUrl.trim()
    if (url !== (profile.productUrl ?? "")) out.productUrl = url || null
    if (adjustment.reset) out.inclineAdjustment = null
    else if (adjustment.value !== profile.inclineAdjustment) out.inclineAdjustment = adjustment.value
    if (maxIncline.reset) out.maxInclinePercent = null
    else if (maxIncline.value !== profile.maxInclinePercent) out.maxInclinePercent = maxIncline.value
    if (specs.reset) out.specs = null
    else {
      const rows = specs.rows.map(({ label, value }) => ({ label: label.trim(), value: value.trim() })).filter((s) => s.label || s.value)
      const same = rows.length === profile.specs.length && rows.every((s, i) => s.label === profile.specs[i].label && s.value === profile.specs[i].value)
      if (!same) out.specs = rows
    }
    return out
  }

  const submit = (event: FormEvent) => {
    event.preventDefault()
    const body = change()
    if (Object.keys(body).length === 0) return onDone()
    // A line with a value but no label cannot be saved: say so here rather than send it.
    if (body.specs?.some((s) => !s.label)) return setError("Each specification needs a label.")
    setError(null)
    // mutateAsync, not mutate's callbacks: the saved profile gives this form a new key, so it is remounted before
    // they would run, and they never do (the sheet stayed open after Save).
    save.mutateAsync(body).then(onDone, (e: Error) => setError(e.message))
  }

  const setRow = (key: number, part: Partial<DeviceSpec>) => setSpecs((s) => ({ reset: false, rows: s.rows.map((r) => (r.key === key ? { ...r, ...part } : r)) }))
  const addRow = () => {
    setSpecs((s) => ({ reset: false, rows: [...s.rows, { key: nextKey, label: "", value: "" }] }))
    setNextKey((k) => k + 1)
  }

  const driverSpecs: DeviceSpec[] = driver?.specs ?? []
  const shownSpecs: Row[] = specs.reset ? driverSpecs.map((s, key) => ({ ...s, key: -1 - key })) : specs.rows
  const adjustmentShown = adjustment.reset ? (driver?.inclineAdjustment ?? "none") : adjustment.value
  const maxShown = maxIncline.reset ? (driver?.maxInclinePercent ?? null) : maxIncline.value

  return (
    <form onSubmit={submit} className="contents">
      <div className="flex min-h-0 flex-1 scroll-y-stable flex-col gap-6 border-t px-5 pt-4 pb-6 *:shrink-0">
        <PhotoStage deviceId={profile.deviceId} summary={summary} name={name} editable />

        <Group title="Product">
          <Labeled id={ids.name} label="Name it is sold under" note={<Source what="name" source={productName.reset ? (driver ? "driver" : "device") : own.productName} onReset={own.productName === "user" && !productName.reset ? () => setProductName({ value: driver?.productName ?? "", reset: true }) : undefined} />}>
            <Input
              id={ids.name}
              value={productName.value}
              maxLength={100}
              placeholder={productName.reset ? "The treadmill's own name" : undefined}
              onChange={(e) => setProductName({ value: e.target.value, reset: false })}
              className="select-text"
            />
          </Labeled>
          <Labeled id={ids.url} label="Product page" note={<p className="text-caption text-muted-foreground">A link to the maker's or shop's page, for later.</p>}>
            <Input id={ids.url} type="url" inputMode="url" value={productUrl} maxLength={500} placeholder="https://" onChange={(e) => setProductUrl(e.target.value)} className="select-text" />
          </Labeled>
        </Group>

        <Group title="Incline">
          <Labeled
            id={ids.adjustment}
            label="How it is raised"
            note={<Source what="how the incline is raised" source={adjustment.reset ? (driver?.inclineAdjustment ? "driver" : "device") : own.inclineAdjustment} onReset={own.inclineAdjustment === "user" && !adjustment.reset ? () => setAdjustment({ value: driver?.inclineAdjustment ?? "none", reset: true }) : undefined} />}
          >
            <ToggleGroup
              id={ids.adjustment}
              variant="segmented"
              aria-label="How the incline is raised"
              value={[adjustmentShown]}
              onValueChange={([v]) => v && setAdjustment({ value: v as InclineAdjustment, reset: false })}
            >
              {ADJUSTMENTS.map((a) => (
                <ToggleGroupItem key={a.value} value={a.value}>
                  {a.label}
                </ToggleGroupItem>
              ))}
            </ToggleGroup>
          </Labeled>
          <Labeled
            id={ids.max}
            label="Highest incline"
            note={<Source what="highest incline" source={maxIncline.reset ? (driver?.maxInclinePercent != null ? "driver" : "none") : own.maxInclinePercent} onReset={own.maxInclinePercent === "user" && !maxIncline.reset ? () => setMaxIncline({ value: driver?.maxInclinePercent ?? null, reset: true }) : undefined} />}
          >
            <NumberField
              id={ids.max}
              label="highest incline"
              value={maxShown}
              min={0}
              max={40}
              step={0.5}
              unit="%"
              placeholder="–"
              disabled={adjustmentShown === "none"}
              onValueChange={(v) => setMaxIncline({ value: v, reset: false })}
              className="w-36"
            />
          </Labeled>
          {adjustmentShown === "manual" && (maxShown ?? 0) > 0 && (
            <p className="text-caption text-pretty text-muted-foreground">
              A switch for the {formatIncline(maxShown!)} incline shows on Today and here, for when it is raised.
            </p>
          )}
        </Group>

        <Group
          title="Specifications"
          aside={
            <Source
              source={specs.reset ? (driver ? "driver" : "none") : own.specs}
              onReset={own.specs === "user" && !specs.reset ? () => setSpecs((s) => ({ ...s, reset: true })) : undefined}
              resetLabel="Back to the treadmill's own list"
            />
          }
        >
          {shownSpecs.length > 0 && (
            <ul className="grid gap-2" aria-label="Specifications">
              {shownSpecs.map((row, i) => (
                <li key={row.key} className="grid grid-cols-[minmax(0,2fr)_minmax(0,3fr)_auto] items-center gap-2">
                  <Input aria-label={`Specification ${i + 1}, label`} value={row.label} maxLength={60} placeholder="Label" disabled={specs.reset} onChange={(e) => setRow(row.key, { label: e.target.value })} className="select-text" />
                  <Input aria-label={`Specification ${i + 1}, value`} value={row.value} maxLength={200} placeholder="Value" disabled={specs.reset} onChange={(e) => setRow(row.key, { value: e.target.value })} className="select-text" />
                  <Button
                    variant="ghost"
                    size="icon-sm"
                    aria-label={`Remove ${row.label || `specification ${i + 1}`}`}
                    className="text-muted-foreground"
                    disabled={specs.reset}
                    onClick={() => setSpecs((s) => ({ ...s, rows: s.rows.filter((r) => r.key !== row.key) }))}
                  >
                    <X aria-hidden />
                  </Button>
                </li>
              ))}
            </ul>
          )}
          <Button
            variant="ghost"
            size="sm"
            className="-ml-2 justify-self-start text-muted-foreground"
            onClick={() => (specs.reset ? setSpecs({ rows: driverSpecs.map((s, key) => ({ ...s, key: nextKey + key })), reset: false }) : addRow())}
          >
            <Plus data-icon="inline-start" />
            {specs.reset ? "Edit this list" : "Add a line"}
          </Button>
        </Group>
      </div>
      <SheetFooter className="items-center justify-between gap-3">
        {/* The app's refusal, in its words; the line is there either way so the buttons never move. */}
        <p role="alert" className="min-w-0 flex-1 text-caption text-pretty text-destructive">
          {error}
        </p>
        <div className="flex shrink-0 gap-2">
          <Button variant="ghost" onClick={onDone}>
            Cancel
          </Button>
          <Button type="submit" loading={save.isPending}>
            Save
          </Button>
        </div>
      </SheetFooter>
    </form>
  )
}

function Group({ title, aside, children }: { title: string; aside?: ReactNode; children: ReactNode }) {
  return (
    <section className="grid gap-3">
      <div className="flex min-h-5 items-baseline justify-between gap-3">
        <h3 className="text-ui text-muted-foreground">{title}</h3>
        {aside}
      </div>
      {children}
    </section>
  )
}

function Labeled({ id, label, note, children }: { id: string; label: string; note?: ReactNode; children: ReactNode }) {
  return (
    <div className="grid gap-1.5">
      <label htmlFor={id} className="text-body">
        {label}
      </label>
      {children}
      {note}
    </div>
  )
}

/** Where a value comes from, quietly, with the way back to the treadmill's own when the user changed it. */
function Source({ source, onReset, resetLabel = "Use the treadmill's own", what }: { source: DeviceProfile["sources"]["specs"]; onReset?: () => void; resetLabel?: string; what?: string }) {
  const words = sourceWords(source)
  if (!words && !onReset) return null
  return (
    <p className="flex min-h-5 flex-wrap items-center gap-x-2 text-caption text-muted-foreground">
      {words}
      {onReset && (
        <button type="button" onClick={onReset} aria-label={what ? `${resetLabel}: ${what}` : undefined} className="inline-flex items-center gap-1 rounded-sm underline decoration-border underline-offset-2 outline-none hover:text-foreground hover:decoration-current focus-ring">
          <RotateCcw aria-hidden className="size-3" />
          {resetLabel}
        </button>
      )}
    </p>
  )
}
