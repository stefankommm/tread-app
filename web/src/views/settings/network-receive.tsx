import { useMutation, useQueryClient } from "@tanstack/react-query"
import { RefreshCw, TriangleAlert, Wifi, WifiOff } from "lucide-react"
import { useId, type ReactNode } from "react"
import { toast } from "sonner"

import { Button } from "@/components/ui/button"
import { Switch } from "@/components/ui/switch"
import { api } from "@/lib/api"
import type { SourcesResponse } from "@/lib/api-types"
import { qk } from "@/lib/query-keys"
import { cue } from "@/lib/sound/cues"

import { CopyButton } from "./copy-button"

/**
 * Receiving steps from the phone over the local network: the switch (the app opens or closes its port only when it
 * starts, so a change says it waits for that), and while it is on, the address and token to paste into the phone's
 * shortcut, a new token, and what that exposes.
 */
export function NetworkReceive({ health, disabled }: { health: SourcesResponse["appleHealth"]; disabled: boolean }) {
  const switchId = useId()
  const queryClient = useQueryClient()
  const ingest = health.ingest
  // What the next start will do: the port as it is now, unless a change is waiting for the restart.
  const wanted = (ingest !== null) !== health.ingestPendingRestart
  const answered = (sources: SourcesResponse) => queryClient.setQueryData(qk.sources, sources)
  const toggle = useMutation({
    mutationFn: api.setIngest,
    onMutate: (on) => cue.toggle(on),
    onSuccess: answered,
    onError: (error) => toast.error(error.message),
  })
  const renew = useMutation({
    mutationFn: api.renewIngestToken,
    onSuccess: (sources) => {
      answered(sources)
      cue.done()
      toast("New token made", { description: "The old one no longer works: paste this one into your phone's shortcut." })
    },
    onError: (error) => toast.error(error.message),
  })

  return (
    <div className="grid gap-3">
      <div className="flex items-center justify-between gap-4">
        <label htmlFor={switchId} className="flex min-w-0 items-start gap-2 text-ui text-muted-foreground">
          {ingest ? <Wifi aria-hidden className="mt-0.5 size-3.5 shrink-0 text-primary" /> : <WifiOff aria-hidden className="mt-0.5 size-3.5 shrink-0" />}
          {health.ingestPendingRestart
            ? wanted
              ? "Turns on the next time Tread starts."
              : "Turns off the next time Tread starts. Until then, phones with the token can still send steps."
            : ingest
              ? "On. A shortcut or app on your phone can send steps here, with this address and token."
              : "Off, so nothing outside this Mac can reach Tread."}
        </label>
        <Switch
          id={switchId}
          aria-label="Receive steps over the network"
          checked={toggle.isPending ? toggle.variables : wanted}
          disabled={disabled || toggle.isPending}
          onCheckedChange={(on) => toggle.mutate(on)}
        />
      </div>
      {ingest && (
        <>
          <div className="grid gap-2 rounded-lg border p-3">
            <Secret label="Address" value={ingest.url} copy="Copy the address" />
            <Secret
              label="Token"
              value={ingest.token}
              copy="Copy the token"
              extra={
                <Button variant="ghost" size="icon-sm" aria-label="Make a new token" title="Make a new token" loading={renew.isPending} disabled={disabled} onClick={() => renew.mutate()}>
                  <RefreshCw aria-hidden />
                </Button>
              }
            />
          </div>
          <div className="flex items-start gap-2.5 rounded-lg border border-amber-500/25 bg-amber-500/[0.05] px-3 py-2.5 text-ui">
            <TriangleAlert aria-hidden className="mt-0.5 size-3.5 shrink-0 text-amber-600 dark:text-amber-400" />
            <p>
              Anyone on this network who has the token can add steps to your history. The address is plain HTTP, so others on the same Wi-Fi could read what your
              phone sends. Keep it on only on networks you trust.
            </p>
          </div>
        </>
      )}
    </div>
  )
}

function Secret({ label, value, copy, extra }: { label: ReactNode; value: string; copy: string; extra?: ReactNode }) {
  return (
    <div className="grid grid-cols-[4.5rem_minmax(0,1fr)_auto] items-center gap-2">
      <span className="text-ui text-muted-foreground">{label}</span>
      <code className="truncate font-sans text-body tabular-nums select-all" title={value}>
        {value}
      </code>
      <span className="flex items-center">
        {extra}
        <CopyButton value={value} label={copy} />
      </span>
    </div>
  )
}
