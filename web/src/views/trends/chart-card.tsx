import type { ReactNode } from "react"

import { cn } from "@/lib/utils"

/**
 * A Trends section: a titled card with an optional caption under the title and something on the right (a switch,
 * a legend). The same card Today's "Through the day" uses.
 */
export function ChartCard({
  id,
  title,
  caption,
  action,
  children,
  className,
}: {
  id: string
  title: ReactNode
  caption?: ReactNode
  action?: ReactNode
  children: ReactNode
  className?: string
}) {
  return (
    <section aria-labelledby={id} className={cn("flex min-w-0 flex-col rounded-xl border bg-card p-4 shadow-xs", className)}>
      <header className="mb-4 flex flex-wrap items-start justify-between gap-x-4 gap-y-2">
        <div className="min-w-0">
          <h2 id={id} className="text-title">
            {title}
          </h2>
          {caption && <div className="mt-0.5 text-ui text-muted-foreground tabular-nums">{caption}</div>}
        </div>
        {action && <div className="flex shrink-0 items-center gap-3">{action}</div>}
      </header>
      {children}
    </section>
  )
}

/** A legend entry: a small swatch (a dot, or a short line for a line series) and its words. */
export function LegendKey({ swatch, line = false, dashed = false, children }: { swatch: string; line?: boolean; dashed?: boolean; children: ReactNode }) {
  return (
    <span className="flex items-center gap-1.5 text-caption whitespace-nowrap text-muted-foreground">
      {line ? (
        <span aria-hidden className={cn("h-0 w-3 border-t-[1.5px]", dashed && "border-dashed")} style={{ borderColor: swatch }} />
      ) : (
        <span aria-hidden className="size-2 rounded-[2px]" style={{ background: swatch }} />
      )}
      {children}
    </span>
  )
}
