import { useMutation, useQueryClient } from "@tanstack/react-query"
import { FileArchive, Trash2 } from "lucide-react"
import { useState } from "react"
import { toast } from "sonner"

import { AlertDialog, AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogMedia, AlertDialogPopup, AlertDialogTitle } from "@/components/ui/alert-dialog"
import { Button } from "@/components/ui/button"
import { useNow } from "@/hooks/use-now"
import { api } from "@/lib/api"
import type { ImportBatch } from "@/lib/api-types"
import { formatAgo, formatDayShort, formatNumber, formatSteps } from "@/lib/format"
import { refreshAppState } from "@/lib/live-state"
import { qk } from "@/lib/query-keys"
import { cue } from "@/lib/sound/cues"

/** The imports so far, newest first, each removable (which takes out exactly the steps it brought in). */
export function ImportList({ batches, disabled }: { batches: ImportBatch[]; disabled: boolean }) {
  const queryClient = useQueryClient()
  const now = useNow()
  const [removing, setRemoving] = useState<ImportBatch | null>(null)
  const remove = useMutation({
    mutationFn: (batch: ImportBatch) => api.deleteImportBatch(batch.id),
    onSuccess: () => {
      cue.toggle(false)
      void queryClient.invalidateQueries({ queryKey: qk.sources })
      void queryClient.invalidateQueries({ queryKey: qk.history })
      void refreshAppState()
      setRemoving(null)
    },
    onError: (error) => toast.error(error.message),
  })

  return (
    <>
      <ul className="divide-y divide-border/70 rounded-lg border">
        {[...batches].reverse().map((b) => (
          <li key={b.id} className="flex items-center gap-3 px-3 py-2.5">
            <FileArchive aria-hidden className="size-4 shrink-0 text-muted-foreground" />
            <div className="min-w-0 flex-1">
              <p className="truncate text-body">
                {b.fileName ?? "Apple Health"} <span className="text-muted-foreground">· {formatAgo(b.importedAt, now)}</span>
              </p>
              <p className="truncate text-ui text-muted-foreground tabular-nums">
                {formatSteps(b.steps)} steps · {formatNumber(b.samples)} samples
                {b.from && b.to && ` · ${formatDayShort(b.from) === formatDayShort(b.to) ? formatDayShort(b.from) : `${formatDayShort(b.from)} – ${formatDayShort(b.to)}`}`}
              </p>
            </div>
            <Button variant="ghost" size="icon-sm" aria-label={`Remove the import of ${formatDayShort(b.importedAt)}`} title="Remove" onClick={() => setRemoving(b)} disabled={disabled}>
              <Trash2 aria-hidden />
            </Button>
          </li>
        ))}
      </ul>

      <AlertDialog open={!!removing} onOpenChange={(open) => !open && setRemoving(null)}>
        <AlertDialogPopup>
          <AlertDialogHeader>
            <AlertDialogMedia>
              <Trash2 className="text-destructive" />
            </AlertDialogMedia>
            <AlertDialogTitle>Remove this import?</AlertDialogTitle>
            <AlertDialogDescription>
              The {removing ? formatSteps(removing.steps) : ""} phone steps it brought in leave your history. Treadmill walks are not touched, and you can import the
              file again later.
            </AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <Button variant="ghost" onClick={() => setRemoving(null)}>
              Cancel
            </Button>
            <Button variant="danger" loading={remove.isPending} onClick={() => removing && remove.mutate(removing)}>
              Remove
            </Button>
          </AlertDialogFooter>
        </AlertDialogPopup>
      </AlertDialog>
    </>
  )
}
