import { useMutation, useQueryClient } from "@tanstack/react-query"
import { Plus, X } from "lucide-react"
import { useId, useState } from "react"
import { toast } from "sonner"

import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"
import { NumberField } from "@/components/ui/number-field"
import { api } from "@/lib/api"
import type { ManualEntry } from "@/lib/api-types"
import { formatDayShort, formatSteps } from "@/lib/format"
import { useAppState } from "@/lib/live-state"
import { qk } from "@/lib/query-keys"
import { cue } from "@/lib/sound/cues"

/** Steps added by hand to a day (a hike with the phone left in the car), each removable. */
export function ManualEntries({ entries }: { entries: ManualEntry[] }) {
  const queryClient = useQueryClient()
  const remove = useMutation({
    mutationFn: (entry: ManualEntry) => api.deleteManualEntry(entry.id),
    onSuccess: (_, entry) => {
      toast.success(`Removed ${formatSteps(entry.steps)} steps from ${formatDayShort(entry.date)}`)
      cue.toggle(false)
      void queryClient.invalidateQueries({ queryKey: qk.history })
    },
    onError: (error) => toast.error(error.message),
  })
  return (
    <ul className="grid divide-y divide-border/70">
      {entries.map((e) => (
        <li key={e.id} className="flex items-center gap-2.5 py-2">
          <span aria-hidden className="size-2 shrink-0 rounded-full bg-source-manual" />
          <span className="flex min-w-0 flex-1 flex-col">
            <span className="text-body tabular-nums">
              {formatSteps(e.steps)} <span className="text-ui text-muted-foreground">steps</span>
            </span>
            {e.note && <span className="truncate text-ui text-muted-foreground select-text">{e.note}</span>}
          </span>
          <Button
            variant="ghost"
            size="icon-sm"
            aria-label={`Remove ${formatSteps(e.steps)} steps added by hand`}
            disabled={remove.isPending && remove.variables?.id === e.id}
            onClick={() => remove.mutate(e)}
            className="text-muted-foreground hover:text-destructive"
          >
            <X />
          </Button>
        </li>
      ))}
    </ul>
  )
}

/**
 * "Add steps" for a day, folded into one button until it is wanted. The app merges these with the other sources,
 * so they count once in the day's total.
 */
export function AddSteps({ date, open, onOpenChange }: { date: string; open: boolean; onOpenChange: (open: boolean) => void }) {
  const queryClient = useQueryClient()
  const stepsId = useId()
  const [steps, setSteps] = useState<number | null>(null)
  const [note, setNote] = useState("")
  const day = useAppState().app?.today
  const add = useMutation({
    mutationFn: () => api.addManualEntry({ date, steps: steps ?? 0, note: note.trim() || null }),
    onSuccess: (entry) => {
      toast.success(`Added ${formatSteps(entry.steps)} steps to ${formatDayShort(entry.date)}`)
      // Steps that reach today's goal are answered by the goal chime itself, a moment later.
      const reachesGoal = day?.date === entry.date && !day.goalMet && day.steps + entry.steps >= day.goal
      if (!reachesGoal) cue.done()
      setSteps(null)
      setNote("")
      onOpenChange(false)
      void queryClient.invalidateQueries({ queryKey: qk.history })
    },
    onError: (error) => toast.error(error.message),
  })

  if (!open) {
    return (
      <Button variant="outline" size="sm" className="justify-self-start" onClick={() => onOpenChange(true)}>
        <Plus data-icon="inline-start" />
        Add steps
      </Button>
    )
  }
  return (
    <form
      // The browser's own check would ask for a multiple of the step counted from min (1, 101, … 2,401): any count
      // of steps is fine, and the button already stays off until there is one.
      noValidate
      className="grid gap-2.5 rounded-lg border bg-card p-3 shadow-xs"
      onSubmit={(event) => {
        event.preventDefault()
        if (steps && steps > 0) add.mutate()
      }}
      onKeyDown={(event) => {
        if (event.key === "Escape") {
          event.stopPropagation()
          onOpenChange(false)
        }
      }}
    >
      <label htmlFor={stepsId} className="text-caption text-muted-foreground">
        Steps to add on {formatDayShort(date)}
      </label>
      <NumberField
        id={stepsId}
        value={steps}
        onValueChange={(v) => setSteps(v)}
        min={1}
        max={100_000}
        step={100}
        largeStep={1000}
        placeholder="2,500"
        className="w-full"
      />
      <Input value={note} onChange={(e) => setNote(e.target.value)} maxLength={200} placeholder="Note (optional): what was it?" aria-label="Note" />
      <div className="flex justify-end gap-2">
        <Button type="button" variant="ghost" size="sm" onClick={() => onOpenChange(false)}>
          Cancel
        </Button>
        <Button type="submit" size="sm" disabled={!steps || steps <= 0} loading={add.isPending}>
          Add steps
        </Button>
      </div>
    </form>
  )
}
