import { ImagePlus, ImageUp, Trash2, X } from "lucide-react"
import { useRef, useState, type DragEvent } from "react"

import { Button } from "@/components/ui/button"
import { Skeleton } from "@/components/ui/skeleton"
import { usePhotoActions, usePhotoUrl } from "@/hooks/use-device-profile"
import type { DeviceProfileSummary } from "@/lib/api-types"
import { formatPercent } from "@/lib/format"
import { cn } from "@/lib/utils"

import { TreadmillDrawing } from "./profile-drawing"

const ACCEPT = "image/jpeg,image/png,image/webp,image/heic,image/heif,.heic,.heif"

/**
 * A treadmill's photo on its stage: a box of a fixed 2:1 shape, so nothing around it moves while the photo loads,
 * is replaced or is removed. Without a photo it shows a line drawing. `editable`: a file dropped on it or chosen
 * becomes the photo (the upload's progress runs along the bottom, the app's refusal shows over the stage), and a
 * photo can be replaced or removed from the corner buttons (shown on hover and keyboard focus).
 */
export function PhotoStage({
  deviceId,
  summary,
  name,
  editable = false,
  className,
}: {
  deviceId: number
  summary: DeviceProfileSummary
  name: string
  editable?: boolean
  className?: string
}) {
  const photo = usePhotoUrl(deviceId, summary.photoVersion)
  const actions = usePhotoActions(deviceId, summary.photoVersion)
  const input = useRef<HTMLInputElement>(null)
  const [over, setOver] = useState(false)
  // A photo the engine cannot draw (a HEIC on an older macOS, damaged bytes): the drawing stands in.
  const [broken, setBroken] = useState<string | null>(null)
  const uploading = actions.progress !== null
  const busy = uploading || actions.removing

  const choose = () => input.current?.click()
  const take = (file: File | undefined) => file && actions.upload(file)
  const drag = editable
    ? {
        onDragOver: (e: DragEvent) => {
          e.preventDefault()
          if (!over) setOver(true)
        },
        onDragLeave: (e: DragEvent) => {
          if (!e.currentTarget.contains(e.relatedTarget as Node | null)) setOver(false)
        },
        onDrop: (e: DragEvent) => {
          e.preventDefault()
          setOver(false)
          if (!busy) take(e.dataTransfer.files[0])
        },
      }
    : {}

  return (
    <div
      data-slot="photo-stage"
      className={cn(
        "group/photo relative isolate aspect-[2/1] w-full overflow-hidden rounded-xl bg-gradient-to-b from-muted/40 to-muted ring-1 ring-foreground/5 ring-inset dark:from-muted/30 dark:to-muted/70",
        className,
      )}
      {...drag}
    >
      {summary.hasPhoto ? (
        photo.url && photo.url !== broken ? (
          <img src={photo.url} alt={`Photo of ${name}`} draggable={false} onError={() => setBroken(photo.url)} className="absolute inset-0 size-full object-contain p-[6%]" />
        ) : photo.failed || (photo.url && photo.url === broken) ? (
          <TreadmillDrawing className="absolute top-1/2 left-1/2 h-auto w-[72%] -translate-x-1/2 -translate-y-1/2 text-muted-foreground/45" />
        ) : (
          <Skeleton className="absolute inset-0 rounded-none" />
        )
      ) : (
        <TreadmillDrawing className="absolute top-1/2 left-1/2 h-auto w-[72%] -translate-x-1/2 -translate-y-1/2 text-muted-foreground/45" />
      )}

      {editable && !summary.hasPhoto && (
        <button
          type="button"
          onClick={choose}
          disabled={busy}
          className="absolute inset-0 flex items-end justify-center rounded-xl pb-[5%] text-caption text-muted-foreground outline-none transition-colors hover:bg-foreground/[0.03] hover:text-foreground focus-ring-inset disabled:pointer-events-none"
        >
          <span className="flex items-center gap-1.5">
            <ImagePlus aria-hidden className="size-3.5" />
            Add a photo
          </span>
        </button>
      )}

      {editable && summary.hasPhoto && (
        <div className="absolute top-1.5 right-1.5 flex gap-1 opacity-0 transition-opacity group-focus-within/photo:opacity-100 group-hover/photo:opacity-100 pointer-coarse:opacity-100">
          <Button variant="secondary" size="icon-sm" className="bg-background/85 shadow-xs backdrop-blur-sm" aria-label="Replace the photo" title="Replace" disabled={busy} onClick={choose}>
            <ImageUp aria-hidden />
          </Button>
          <Button
            variant="secondary"
            size="icon-sm"
            className="bg-background/85 text-destructive shadow-xs backdrop-blur-sm hover:text-destructive"
            aria-label="Remove the photo"
            title="Remove"
            disabled={busy}
            loading={actions.removing}
            onClick={actions.remove}
          >
            <Trash2 aria-hidden />
          </Button>
        </div>
      )}

      {/* A photo the engine cannot draw: one quiet line over the drawing, and the way to another one. */}
      {editable && summary.hasPhoto && photo.url && photo.url === broken && !uploading && !actions.error && (
        <div className="absolute inset-x-1.5 bottom-1.5 flex items-center gap-2 rounded-lg bg-background/85 py-1 pr-1 pl-2.5 text-caption text-muted-foreground backdrop-blur-sm">
          {/* Two short lines on a narrow stage rather than a cut sentence: it floats over the drawing, nothing moves. */}
          <span className="min-w-0 flex-1 leading-snug text-pretty">This photo cannot be shown here</span>
          <Button variant="ghost" size="xs" className="shrink-0" disabled={busy} onClick={choose}>
            Replace
          </Button>
        </div>
      )}

      {over && (
        <div className="pointer-events-none absolute inset-0 flex items-center justify-center rounded-xl border-2 border-dashed border-primary bg-primary/10 text-ui font-medium text-foreground">
          Drop it to use as the photo
        </div>
      )}

      {uploading && (
        <div className="absolute inset-x-0 bottom-0 flex items-center gap-2 bg-background/85 px-2.5 py-1.5 text-caption text-muted-foreground tabular-nums backdrop-blur-sm" role="status">
          <span className="w-16 shrink-0">{actions.progress! < 1 ? `Sending ${formatPercent(actions.progress!)}` : "Saving…"}</span>
          <span className="relative h-1 min-w-0 flex-1 overflow-hidden rounded-full bg-foreground/10">
            <span className="absolute inset-y-0 left-0 rounded-full bg-primary transition-[width] duration-150" style={{ width: `${Math.round(actions.progress! * 100)}%` }} />
          </span>
        </div>
      )}

      {actions.error && (
        <div role="alert" className="absolute inset-x-1.5 bottom-1.5 flex items-start gap-1.5 rounded-lg border bg-popover/95 py-1.5 pr-1 pl-2.5 text-caption text-pretty text-destructive shadow-xs backdrop-blur-sm">
          <span className="min-w-0 flex-1 py-0.5">{actions.error}</span>
          <Button variant="ghost" size="icon-xs" aria-label="Dismiss" className="shrink-0 text-muted-foreground" onClick={actions.dismissError}>
            <X aria-hidden />
          </Button>
        </div>
      )}

      {editable && (
        <input
          ref={input}
          type="file"
          accept={ACCEPT}
          tabIndex={-1}
          aria-hidden
          className="sr-only"
          onChange={(e) => {
            take(e.target.files?.[0])
            e.target.value = ""
          }}
        />
      )}
    </div>
  )
}
