import { Pencil, Plus, Trash2 } from "lucide-react"
import { useId, useState, type FormEvent, type KeyboardEvent } from "react"

import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"
import { NativeSelect } from "@/components/ui/native-select"
import { NumberField } from "@/components/ui/number-field"
import { useTodayKey } from "@/hooks/use-now"
import type { MaintenanceActions } from "@/hooks/use-maintenance"
import type { MaintenanceEntry, MaintenanceEntryInput, MaintenanceKind } from "@/lib/api-types"
import { formatDayShort, formatDayFull, formatNumber, type Units } from "@/lib/format"
import { cn } from "@/lib/utils"

import { KIND_WORDS, KINDS, shortDistance } from "./care-words"

/** How many entries show before "Show all". */
const FIRST = 3

/**
 * The maintenance log, latest first: each entry with its day, the odometer then, the amount and the note, and Edit
 * (in place, the row turns into the form) and Remove (Undo in the toast). The first three show; the rest fold out
 * below. "Add to the log" opens the same form where the button was. Everything opens downward: nothing above moves.
 */
export function CareLog({ log, units, actions, disabled }: { log: MaintenanceEntry[]; units: Units; actions: MaintenanceActions; disabled: boolean }) {
  const [all, setAll] = useState(false)
  const [editing, setEditing] = useState<number | null>(null)
  const [adding, setAdding] = useState(false)
  const shown = all ? log : log.slice(0, FIRST)
  const year = useTodayKey().slice(0, 4)

  return (
    <div className="grid gap-2">
      {log.length === 0 ? (
        <p className="py-1 text-ui text-muted-foreground">Nothing logged yet. Lubrications, cleaning and notes go here.</p>
      ) : (
        <ul aria-label="Maintenance log" className="grid divide-y divide-border/70">
          {shown.map((entry) =>
            editing === entry.id ? (
              <li key={entry.id} className="py-2">
                <EntryForm
                  entry={entry}
                  units={units}
                  pending={actions.update.isPending}
                  onCancel={() => setEditing(null)}
                  onSave={(change) => actions.update.mutate({ id: entry.id, change }, { onSuccess: () => setEditing(null) })}
                />
              </li>
            ) : (
              <EntryRow
                key={entry.id}
                entry={entry}
                year={year}
                units={units}
                disabled={disabled}
                removing={actions.remove.isPending && actions.remove.variables?.id === entry.id}
                onEdit={() => {
                  setAdding(false)
                  setEditing(entry.id)
                }}
                onRemove={() => actions.remove.mutate(entry)}
              />
            ),
          )}
        </ul>
      )}

      <div className="flex flex-wrap items-start gap-2">
        {adding ? (
          <EntryForm
            units={units}
            pending={actions.add.isPending}
            onCancel={() => setAdding(false)}
            onSave={(entry) => actions.add.mutate({ entry: entry as MaintenanceEntryInput }, { onSuccess: () => setAdding(false) })}
            className="w-full"
          />
        ) : (
          <Button
            variant="outline"
            size="sm"
            disabled={disabled}
            onClick={() => {
              setEditing(null)
              setAdding(true)
            }}
          >
            <Plus data-icon="inline-start" />
            Add to the log
          </Button>
        )}
        {log.length > FIRST && !adding && (
          <Button variant="ghost" size="sm" className="text-muted-foreground" aria-expanded={all} onClick={() => setAll((v) => !v)}>
            {all ? "Show fewer" : `Show all ${log.length}`}
          </Button>
        )}
      </div>
    </div>
  )
}

function EntryRow({
  entry,
  year,
  units,
  disabled,
  removing,
  onEdit,
  onRemove,
}: {
  entry: MaintenanceEntry
  year: string
  units: Units
  disabled: boolean
  removing: boolean
  onEdit: () => void
  onRemove: () => void
}) {
  const words = KIND_WORDS[entry.kind]
  const Icon = words.icon
  const facts = [`at ${shortDistance(entry.atKm, units)}`, entry.amountMl !== null && entry.kind === "lubrication" ? `${formatNumber(entry.amountMl, 1)} ml` : null].filter(Boolean)
  return (
    <li className="group/entry flex items-center gap-3 py-2">
      <span aria-hidden className="flex size-7 shrink-0 items-center justify-center rounded-md bg-muted text-muted-foreground">
        <Icon className="size-3.5" />
      </span>
      <div className="min-w-0 flex-1">
        <p className="flex min-w-0 items-baseline gap-2 text-body">
          <span className="shrink-0">{words.label}</span>
          <span className="truncate text-ui text-muted-foreground tabular-nums">
            <time dateTime={entry.date} title={formatDayFull(entry.date)}>
              {formatDayShort(entry.date)}
              {entry.date.slice(0, 4) !== year && `, ${entry.date.slice(0, 4)}`}
            </time>
            {" · "}
            {facts.join(" · ")}
          </span>
        </p>
        {entry.note && <p className="truncate text-ui text-muted-foreground select-text">{entry.note}</p>}
      </div>
      <div className="flex shrink-0 items-center gap-0.5">
        <Button variant="ghost" size="icon-sm" className="text-muted-foreground" aria-label={`Edit the entry of ${formatDayShort(entry.date)}: ${words.label}`} title="Edit" disabled={disabled} onClick={onEdit}>
          <Pencil />
        </Button>
        <Button
          variant="ghost"
          size="icon-sm"
          className="text-muted-foreground hover:text-destructive"
          aria-label={`Remove the entry of ${formatDayShort(entry.date)}: ${words.label}`}
          title="Remove"
          disabled={disabled || removing}
          onClick={onRemove}
        >
          <Trash2 />
        </Button>
      </div>
    </li>
  )
}

/**
 * Adding or editing an entry: what was done, the day (today by default, never later), the amount for a lubrication,
 * and a note. Only what changed is sent on an edit; a new day lets the app work out the odometer of that day.
 */
function EntryForm({
  entry,
  units,
  pending,
  onCancel,
  onSave,
  className,
}: {
  entry?: MaintenanceEntry
  units: Units
  pending: boolean
  onCancel: () => void
  onSave: (change: Partial<MaintenanceEntryInput>) => void
  className?: string
}) {
  const today = useTodayKey()
  const ids = { kind: useId(), date: useId(), amount: useId(), note: useId() }
  const [kind, setKind] = useState<MaintenanceKind>(entry?.kind ?? "lubrication")
  const [date, setDate] = useState(entry?.date ?? today)
  const [amount, setAmount] = useState<number | null>(entry?.amountMl ?? null)
  const [note, setNote] = useState(entry?.note ?? "")
  const validDate = /^\d{4}-\d{2}-\d{2}$/.test(date) && date <= today

  const submit = (event: FormEvent) => {
    event.preventDefault()
    if (!validDate) return
    const next: MaintenanceEntryInput = { kind, date, amountMl: kind === "lubrication" ? amount : null, note: note.trim() || null }
    if (!entry) return onSave(next)
    const change: Partial<MaintenanceEntryInput> = {}
    if (next.kind !== entry.kind) change.kind = next.kind
    if (next.date !== entry.date) change.date = next.date
    if (next.amountMl !== entry.amountMl) change.amountMl = next.amountMl
    if (next.note !== entry.note) change.note = next.note
    if (Object.keys(change).length === 0) return onCancel()
    onSave(change)
  }
  const onKeyDown = (event: KeyboardEvent) => {
    if (event.key === "Escape") {
      event.stopPropagation()
      onCancel()
    }
  }

  return (
    <form
      noValidate
      aria-label={entry ? "Edit the entry" : "Add to the log"}
      className={cn("grid gap-2.5 rounded-lg border bg-card p-3 shadow-xs", className)}
      onSubmit={submit}
      onKeyDown={onKeyDown}
    >
      <div className="grid grid-cols-[minmax(0,1fr)_minmax(0,1fr)] gap-2.5 @lg:grid-cols-[minmax(0,1.3fr)_minmax(0,1fr)_minmax(0,1fr)]">
        <div className="grid min-w-0 gap-1 max-@lg:col-span-2">
          <label htmlFor={ids.kind} className="text-caption text-muted-foreground">
            What
          </label>
          <NativeSelect id={ids.kind} value={kind} onChange={(e) => setKind(e.target.value as MaintenanceKind)} autoFocus={!entry}>
            {KINDS.map((k) => (
              <option key={k} value={k}>
                {KIND_WORDS[k].option}
              </option>
            ))}
          </NativeSelect>
        </div>
        <div className="grid min-w-0 gap-1">
          <label htmlFor={ids.date} className="text-caption text-muted-foreground">
            Day
          </label>
          <Input id={ids.date} type="date" value={date} max={today} onChange={(e) => setDate(e.target.value)} aria-invalid={!validDate || undefined} className="tabular-nums" />
        </div>
        {/* The amount's place stays when it does not apply, so the form keeps its shape as the kind changes. */}
        <div className={cn("grid min-w-0 gap-1", kind !== "lubrication" && "invisible")} aria-hidden={kind !== "lubrication" || undefined}>
          <label htmlFor={ids.amount} className="text-caption text-muted-foreground">
            Amount
          </label>
          <NumberField
            id={ids.amount}
            label="amount"
            value={amount}
            onValueChange={setAmount}
            min={0}
            max={1000}
            step={1}
            format={{ maximumFractionDigits: 1 }}
            unit="ml"
            placeholder="8"
            disabled={kind !== "lubrication"}
            className="w-full"
          />
        </div>
      </div>
      <div className="grid gap-1">
        <label htmlFor={ids.note} className="text-caption text-muted-foreground">
          Note
        </label>
        <Input id={ids.note} value={note} onChange={(e) => setNote(e.target.value)} maxLength={1000} placeholder="Optional: what you used, what you noticed" autoFocus={!!entry} />
      </div>
      <div className="flex items-center justify-end gap-2">
        {entry && <span className="mr-auto truncate text-caption text-muted-foreground tabular-nums">Odometer then: {shortDistance(entry.atKm, units)}</span>}
        <Button type="button" variant="ghost" size="sm" onClick={onCancel} aria-label={entry ? "Cancel the change to the entry" : "Cancel the new entry"}>
          Cancel
        </Button>
        <Button type="submit" size="sm" disabled={!validDate} loading={pending} aria-label={entry ? "Save the entry" : "Add the entry"}>
          {entry ? "Save" : "Add"}
        </Button>
      </div>
    </form>
  )
}
