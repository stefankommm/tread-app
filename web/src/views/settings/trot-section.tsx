import { useMutation, useQueryClient } from "@tanstack/react-query"
import { Footprints, Trash2 } from "lucide-react"
import { useState, type ReactNode } from "react"
import { toast } from "sonner"

import { AlertDialog, AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogMedia, AlertDialogPopup, AlertDialogTitle } from "@/components/ui/alert-dialog"
import { Button } from "@/components/ui/button"
import { useNow } from "@/hooks/use-now"
import { useTrot } from "@/hooks/use-trot"
import { api } from "@/lib/api"
import type { ImportBatch, TrotStatus } from "@/lib/api-types"
import { formatAgo, formatDayShort, formatSteps, plural } from "@/lib/format"
import { refreshAppState, type LiveState } from "@/lib/live-state"
import { qk } from "@/lib/query-keys"
import { cue } from "@/lib/sound/cues"

import { SettingsSection } from "./settings-layout"

/**
 * Trot, another app for this walking pad, when it is on this Mac (GET /api/trot): what its walks would bring, importing
 * them (POST /api/import/trot), Undo right after (the batch deleted), and the last import afterwards, which can still be
 * removed (with a confirmation: every walk from Trot leaves the history, and can be imported again). Trot's own files
 * are only read. Nothing shows while Trot is not on this Mac.
 */
export function TrotSection({ live }: { live: LiveState }) {
  const trot = useTrot(live).data
  if (!trot?.detected) return null
  return (
    <SettingsSection
      id="settings-trot"
      title="Trot"
      description="Another app for your treadmill, found on this Mac. Tread can bring in the walks it recorded; Trot's files are only read."
    >
      <TrotImport trot={trot} disabled={live.offline} />
    </SettingsSection>
  )
}

function TrotImport({ trot, disabled }: { trot: TrotStatus; disabled: boolean }) {
  const queryClient = useQueryClient()
  // The import just made here, which Undo takes back. Only a first import: a later one adds to the same batch, and
  // removing the batch would take every Trot walk with it.
  const [done, setDone] = useState<{ batch: ImportBatch; walks: number } | null>(null)
  const refresh = () => {
    void queryClient.invalidateQueries({ queryKey: qk.trot })
    void queryClient.invalidateQueries({ queryKey: qk.history })
    void refreshAppState()
  }

  const importWalks = useMutation({
    mutationFn: api.importTrot,
    onSuccess: (batch) => {
      const before = trot.lastImport
      refresh()
      if (before && batch.importedAt === before.importedAt) {
        toast("No new walks in Trot since the last import")
        return
      }
      cue.done()
      if (before) toast.success(`Added ${formatSteps(batch.steps - before.steps)} steps of new walks from Trot`)
      else setDone({ batch, walks: trot.importable?.sessions ?? 0 })
    },
    onError: (error) => toast.error(error.message),
  })
  const [removing, setRemoving] = useState<ImportBatch | null>(null)
  const undo = useMutation({
    mutationFn: (batch: ImportBatch) => api.deleteImportBatch(batch.id),
    onSuccess: () => {
      cue.toggle(false)
      setDone(null)
      setRemoving(null)
      refresh()
    },
    onError: (error) => toast.error(error.message),
  })

  const found = trot.importable
  let title: ReactNode
  let detail: ReactNode
  let action: ReactNode = null
  if (done) {
    title = `Imported ${plural(done.walks, "walk")} · ${formatSteps(done.batch.steps)} steps`
    detail = "They are in your days and trends now, as treadmill walks."
    action = (
      <Button variant="outline" size="sm" loading={undo.isPending} disabled={disabled} onClick={() => undo.mutate(done.batch)}>
        Undo
      </Button>
    )
  } else if (trot.lastImport) {
    title = <LastImport batch={trot.lastImport} />
    detail = "Importing again adds only walks Trot recorded since."
    const last = trot.lastImport
    action = (
      <div className="flex shrink-0 items-center gap-1">
        <Button variant="outline" size="sm" loading={importWalks.isPending} disabled={disabled || !found} onClick={() => importWalks.mutate()}>
          Import again
        </Button>
        <Button variant="ghost" size="icon-sm" aria-label="Remove the walks imported from Trot" title="Remove" disabled={disabled} onClick={() => setRemoving(last)}>
          <Trash2 aria-hidden />
        </Button>
      </div>
    )
  } else if (found && found.sessions > 0) {
    title = `Found ${plural(found.sessions, "walk")} on ${plural(found.days, "day")}${found.from ? ` (${span(found.from, found.to)})` : ""}, ${formatSteps(found.steps)} steps`
    detail = "Counted by the treadmill's own step counter. Walks Tread recorded too are left out."
    action = (
      <Button size="sm" loading={importWalks.isPending} disabled={disabled} onClick={() => importWalks.mutate()}>
        Import walks
      </Button>
    )
  } else {
    title = found ? "No ended walks in Trot yet" : "Trot's walks could not be read"
    detail = found ? "Walks Trot records show up here, ready to import." : "Its database is there, but Tread could not open it."
  }

  return (
    <div className="flex flex-wrap items-center gap-x-4 gap-y-3 px-4 py-4">
      <span aria-hidden className="flex size-9 shrink-0 items-center justify-center rounded-lg bg-source-treadmill/15 text-source-treadmill">
        <Footprints className="size-4.5" />
      </span>
      <div className="min-w-0 flex-[1_1_16rem]">
        <p className="text-body tabular-nums">{title}</p>
        <p className="text-ui text-muted-foreground">{detail}</p>
      </div>
      {action}

      <AlertDialog open={!!removing} onOpenChange={(open) => !open && setRemoving(null)}>
        <AlertDialogPopup>
          <AlertDialogHeader>
            <AlertDialogMedia>
              <Trash2 className="text-destructive" />
            </AlertDialogMedia>
            <AlertDialogTitle>Remove the walks from Trot?</AlertDialogTitle>
            <AlertDialogDescription>
              The {removing ? formatSteps(removing.steps) : ""} steps of walks imported from Trot leave your history. Walks Tread recorded itself stay, Trot&apos;s
              files are not touched, and you can import them again.
            </AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <Button variant="ghost" onClick={() => setRemoving(null)}>
              Cancel
            </Button>
            <Button variant="danger" loading={undo.isPending} onClick={() => removing && undo.mutate(removing)}>
              Remove
            </Button>
          </AlertDialogFooter>
        </AlertDialogPopup>
      </AlertDialog>
    </div>
  )
}

function LastImport({ batch }: { batch: ImportBatch }) {
  const now = useNow()
  return (
    <>
      Last imported {formatAgo(batch.importedAt, now)} · {formatSteps(batch.steps)} steps
    </>
  )
}

/** "Nov 18", or "Nov 12 – Nov 18". */
function span(from: string, to: string | null): string {
  return !to || to === from ? formatDayShort(from) : `${formatDayShort(from)} – ${formatDayShort(to)}`
}
