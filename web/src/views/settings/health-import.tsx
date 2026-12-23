import { useQueryClient } from "@tanstack/react-query"
import { CheckCircle2, FileArchive, TriangleAlert, Upload } from "lucide-react"
import { useRef, useState, type DragEvent } from "react"

import { Button } from "@/components/ui/button"
import { Spinner } from "@/components/ui/spinner"
import type { ImportBatch } from "@/lib/api-types"
import { formatDayShort, formatNumber, formatPercent, formatSteps } from "@/lib/format"
import { refreshAppState } from "@/lib/live-state"
import { qk } from "@/lib/query-keys"
import { sound } from "@/lib/sound/sound"
import { cn } from "@/lib/utils"

import { uploadAppleHealth } from "./upload"

type Step =
  | { kind: "idle" }
  | { kind: "sending"; file: File; share: number }
  | { kind: "reading"; file: File }
  | { kind: "done"; batch: ImportBatch }
  | { kind: "failed"; file: File; message: string }

function size(bytes: number): string {
  return bytes >= 1e9 ? `${formatNumber(bytes / 1e9, 1)} GB` : bytes >= 1e6 ? `${formatNumber(bytes / 1e6, 1)} MB` : `${formatNumber(Math.max(1, bytes / 1e3))} KB`
}

/**
 * Bringing in an Apple Health export: drop export.zip on the area or pick it, watch it go up, then wait while Tread
 * reads it (the long part for years of data), and see what came in, or why not. History and today's steps refresh
 * as soon as it has landed.
 */
export function HealthImport({ disabled }: { disabled: boolean }) {
  const queryClient = useQueryClient()
  const input = useRef<HTMLInputElement>(null)
  const [step, setStep] = useState<Step>({ kind: "idle" })
  const [over, setOver] = useState(false)
  const busy = step.kind === "sending" || step.kind === "reading"

  const send = async (file: File) => {
    setStep({ kind: "sending", file, share: 0 })
    try {
      const batch = await uploadAppleHealth(
        file,
        (share) => setStep((s) => (s.kind === "sending" ? { ...s, share } : s)),
        () => setStep({ kind: "reading", file }),
      )
      setStep({ kind: "done", batch })
      // Reading years of data takes minutes: the result is heard even with the window behind others.
      sound.play("done")
      void queryClient.invalidateQueries({ queryKey: qk.sources })
      void queryClient.invalidateQueries({ queryKey: qk.history })
      void refreshAppState()
    } catch (error) {
      setStep({ kind: "failed", file, message: error instanceof Error ? error.message : "The import failed." })
      sound.play("nope")
    }
  }

  const onDrop = (event: DragEvent) => {
    event.preventDefault()
    setOver(false)
    const file = event.dataTransfer.files[0]
    if (file && !busy && !disabled) void send(file)
  }

  const choose = () => input.current?.click()

  return (
    <div>
      <input
        ref={input}
        type="file"
        accept=".zip,.xml,application/zip,text/xml,application/xml"
        className="sr-only"
        tabIndex={-1}
        aria-hidden
        onChange={(e) => {
          const file = e.target.files?.[0]
          e.target.value = ""
          if (file) void send(file)
        }}
      />
      <div
        onDragOver={(e) => {
          e.preventDefault()
          if (!busy && !disabled) setOver(true)
        }}
        onDragLeave={() => setOver(false)}
        onDrop={onDrop}
        className={cn(
          "rounded-xl border border-dashed px-4 py-5 transition-colors",
          over ? "border-primary bg-primary/[0.05]" : "bg-muted/30",
          step.kind === "failed" && "border-destructive/40",
        )}
      >
        {step.kind === "idle" && (
          <div className="flex flex-col items-center gap-3 text-center">
            <span aria-hidden className="flex size-10 items-center justify-center rounded-full bg-background text-muted-foreground shadow-xs">
              <Upload className="size-4.5" />
            </span>
            <div>
              <p className="text-body">{over ? "Drop it to import" : "Drop export.zip here"}</p>
              <p className="mt-0.5 text-ui text-muted-foreground">or the export.xml inside it. Importing the same export again changes nothing.</p>
            </div>
            <Button variant="outline" size="sm" onClick={choose} disabled={disabled}>
              Choose file…
            </Button>
          </div>
        )}

        {(step.kind === "sending" || step.kind === "reading") && (
          <div aria-live="polite">
            <div className="flex items-center gap-3">
              <FileArchive aria-hidden className="size-5 shrink-0 text-muted-foreground" />
              <div className="min-w-0 flex-1">
                <p className="truncate text-body">{step.file.name}</p>
                <p className="text-ui text-muted-foreground tabular-nums">
                  {step.kind === "sending"
                    ? `Sending to Tread · ${formatPercent(step.share)} of ${size(step.file.size)}`
                    : "Reading your steps… years of data can take a few minutes."}
                </p>
              </div>
              {step.kind === "reading" && <Spinner className="text-muted-foreground" />}
            </div>
            <div
              role="progressbar"
              aria-label="Import"
              aria-valuemin={0}
              aria-valuemax={100}
              aria-valuenow={step.kind === "sending" ? Math.round(step.share * 100) : undefined}
              className="mt-3 h-1 overflow-hidden rounded-full bg-(--track-fill)"
            >
              <div
                className={cn("h-full rounded-full bg-primary transition-[width] duration-200", step.kind === "reading" && "animate-pulse motion-reduce:animate-none")}
                style={{ width: step.kind === "sending" ? `${step.share * 100}%` : "100%" }}
              />
            </div>
          </div>
        )}

        {step.kind === "done" && (
          <div role="status" className="flex flex-wrap items-start gap-3">
            <CheckCircle2 aria-hidden className="mt-0.5 size-5 shrink-0 text-goal" />
            <div className="min-w-0 flex-[1_1_14rem]">
              <p className="text-body">
                {step.batch.samples === 0 ? "Nothing new in this export" : `${formatSteps(step.batch.steps)} steps imported`}
              </p>
              <p className="mt-0.5 text-ui text-muted-foreground tabular-nums">
                {formatNumber(step.batch.samples)} samples
                {step.batch.from &&
                  step.batch.to &&
                  (formatDayShort(step.batch.from) === formatDayShort(step.batch.to)
                    ? ` on ${formatDayShort(step.batch.from)}`
                    : ` from ${formatDayShort(step.batch.from)} to ${formatDayShort(step.batch.to)}`)}. Your days and trends are
                updated.
              </p>
            </div>
            <Button variant="ghost" size="sm" onClick={() => setStep({ kind: "idle" })}>
              Done
            </Button>
          </div>
        )}

        {step.kind === "failed" && (
          <div role="alert" className="flex flex-wrap items-start gap-3">
            <TriangleAlert aria-hidden className="mt-0.5 size-5 shrink-0 text-destructive" />
            <div className="min-w-0 flex-[1_1_14rem]">
              <p className="text-body">{step.file.name} was not imported</p>
              <p className="mt-0.5 text-ui text-muted-foreground">{step.message}</p>
            </div>
            <div className="flex gap-2">
              <Button variant="ghost" size="sm" onClick={() => setStep({ kind: "idle" })}>
                Cancel
              </Button>
              <Button variant="outline" size="sm" onClick={choose} disabled={disabled}>
                Choose another file…
              </Button>
            </div>
          </div>
        )}
      </div>
    </div>
  )
}
