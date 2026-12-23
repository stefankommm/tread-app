import { FolderOpen, Puzzle } from "lucide-react"

import { Badge } from "@/components/ui/badge"
import { Skeleton } from "@/components/ui/skeleton"
import type { DevicesResponse } from "@/lib/api-types"
import { CopyButton } from "@/views/settings/copy-button"

import { TRANSPORT } from "./capabilities"

/**
 * The drivers Tread has, built in or loaded from the drivers folder, the folder itself, and a few words for someone
 * whose treadmill no driver knows yet: this is where Tread's pluggability shows.
 */
export function DriversCard({ devices }: { devices: DevicesResponse | undefined }) {
  return (
    <section aria-labelledby="devices-drivers">
      <h2 id="devices-drivers" className="text-title">
        Drivers
      </h2>
      <p className="mt-0.5 mb-2.5 text-ui text-muted-foreground">A driver knows how to talk to one kind of treadmill.</p>
      <div className="overflow-hidden rounded-xl border bg-card shadow-xs">
        <ul className="divide-y divide-border/70">
          {devices
            ? devices.drivers.map((d) => (
                <li key={d.id} className="flex items-start gap-3 px-4 py-3.5">
                  <span aria-hidden className="mt-0.5 flex size-8 shrink-0 items-center justify-center rounded-md bg-muted text-muted-foreground">
                    <Puzzle className="size-4" />
                  </span>
                  <div className="min-w-0 flex-1">
                    <p className="flex flex-wrap items-center gap-x-2 gap-y-1 text-body font-medium">
                      {d.name}
                      <Badge variant="outline">{d.builtIn ? "Built in" : "Added"}</Badge>
                    </p>
                    <p className="mt-0.5 text-ui text-muted-foreground">{d.description}</p>
                  </div>
                  <p className="shrink-0 text-right text-ui text-muted-foreground tabular-nums">
                    {TRANSPORT[d.transport]}
                    <br />
                    <span className="select-text">v{d.version}</span>
                  </p>
                </li>
              ))
            : [0, 1].map((i) => (
                <li key={i} className="flex items-center gap-3 px-4 py-3.5">
                  <Skeleton className="size-8 rounded-md" />
                  <div className="grid flex-1 gap-2">
                    <Skeleton className="h-4 w-44" />
                    <Skeleton className="h-3.5 w-72 max-w-full" />
                  </div>
                </li>
              ))}
        </ul>

        <div className="border-t bg-muted/40 px-4 py-3.5">
          <p className="text-ui text-muted-foreground">Drivers folder</p>
          <div className="mt-1.5 flex items-center gap-2">
            <FolderOpen aria-hidden className="size-4 shrink-0 text-muted-foreground" />
            {devices ? (
              <code className="min-w-0 flex-1 truncate font-sans text-body select-all" title={devices.driversFolder}>
                {devices.driversFolder}
              </code>
            ) : (
              <Skeleton className="h-4 flex-1" />
            )}
            <CopyButton value={devices?.driversFolder ?? ""} label="Copy the folder path" disabled={!devices} />
          </div>
        </div>
      </div>

      <div className="mt-3 rounded-xl border border-dashed px-4 py-3.5">
        <p className="text-body font-medium">Have a different treadmill?</p>
        <p className="mt-1 text-ui text-pretty text-muted-foreground">
          Tread can learn it. A driver is a small .NET library that knows the treadmill's Bluetooth messages: put its .dll in the folder above and start
          Tread again, and it appears in this list. To write one, start from <span className="text-foreground select-text">docs/writing-a-driver.md</span> in
          Tread's source; the Urevo driver is the worked example.
        </p>
      </div>
    </section>
  )
}
