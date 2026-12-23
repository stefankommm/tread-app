import { ExternalLink, Plus } from "lucide-react"

import { Button } from "@/components/ui/button"
import { Skeleton } from "@/components/ui/skeleton"
import type { DeviceProfile, DeviceSpec } from "@/lib/api-types"
import { cn } from "@/lib/utils"

import { sourceWords } from "./profile-words"

/**
 * The specifications as a compact grid of facts, label over value, as many columns as fit. Built from whatever the
 * profile lists, in its order: nothing in it is particular to one model.
 */
export function SpecGrid({ specs, className }: { specs: DeviceSpec[]; className?: string }) {
  return (
    <dl className={cn("grid grid-cols-[repeat(auto-fill,minmax(min(100%,10rem),1fr))] gap-x-6 gap-y-3 select-text", className)}>
      {specs.map((s, i) => (
        <div key={`${i}:${s.label}`} className="min-w-0">
          <dt className="text-caption text-muted-foreground">{s.label}</dt>
          <dd className="text-body break-words text-pretty tabular-nums">{s.value || "–"}</dd>
        </div>
      ))}
    </dl>
  )
}

/** The grid while the profile loads: three rows of three. */
export function SpecGridSkeleton() {
  return (
    <div className="grid grid-cols-[repeat(auto-fill,minmax(min(100%,10rem),1fr))] gap-x-6 gap-y-3" aria-busy>
      {Array.from({ length: 6 }, (_, i) => (
        <div key={i} className="grid gap-1.5 py-0.5">
          <Skeleton className="h-3 w-20" />
          <Skeleton className="h-4 w-28" />
        </div>
      ))}
    </div>
  )
}

/**
 * The "Specifications" block of a treadmill: its facts with a quiet word on where they come from, or, when it lists
 * none, a single quiet way to add them (a treadmill without any still looks complete).
 */
export function SpecSection({
  profile,
  onEdit,
  disabled,
  failed = false,
  onRetry,
}: {
  profile: DeviceProfile | undefined
  onEdit: () => void
  disabled?: boolean
  /** The profile could not be loaded: say so in the grid's place, with Try again. */
  failed?: boolean
  onRetry?: () => void
}) {
  const source = !profile ? null : profile.sources.specs === "user" ? "Edited by you" : sourceWords(profile.sources.specs)
  if (!profile && failed) {
    return (
      <div className="flex items-center justify-between gap-4">
        <p className="text-ui text-muted-foreground">The specifications could not be loaded.</p>
        {onRetry && (
          <Button variant="ghost" size="sm" className="-mr-2 text-muted-foreground" onClick={onRetry}>
            Try again
          </Button>
        )}
      </div>
    )
  }
  if (profile && profile.specs.length === 0) {
    return (
      <div className="flex items-center justify-between gap-4">
        <p className="text-ui text-muted-foreground">No specifications yet.</p>
        <Button variant="ghost" size="sm" className="-mr-2 text-muted-foreground" onClick={onEdit} disabled={disabled}>
          <Plus data-icon="inline-start" />
          Add specifications
        </Button>
      </div>
    )
  }
  return (
    <div className="grid gap-3">
      <div className="flex items-baseline justify-between gap-4">
        <h3 className="text-ui text-muted-foreground">Specifications</h3>
        {source && (
          <span className="truncate text-caption text-muted-foreground" title={profile?.sources.specs === "driver" && profile.factsSource ? profile.factsSource : undefined}>
            {source}
          </span>
        )}
      </div>
      {profile ? <SpecGrid specs={profile.specs} /> : <SpecGridSkeleton />}
    </div>
  )
}

/** The product page as a quiet link with its host name: "fitham.cz". */
export function ProductLink({ url, className }: { url: string; className?: string }) {
  let host = url
  try {
    host = new URL(url).host.replace(/^www\./, "")
  } catch {
    // Not a full address: shown as written.
  }
  return (
    <a
      href={url}
      target="_blank"
      rel="noreferrer"
      title={url}
      // WebKit leaves links out of Tab unless the Mac's "Keyboard navigation" is on: an explicit tabindex keeps it reachable.
      tabIndex={0}
      className={cn("inline-flex max-w-full items-center gap-1 rounded-sm text-ui text-muted-foreground underline decoration-border underline-offset-2 outline-none hover:text-foreground hover:decoration-current focus-ring", className)}
    >
      <span className="truncate">Product page · {host}</span>
      <ExternalLink aria-hidden className="size-3 shrink-0" />
    </a>
  )
}
