import type { ReactNode } from "react"

import { cn } from "@/lib/utils"

/**
 * A group of settings: its title and a sentence on the left, the card of rows on the right (stacked when the page is
 * narrow). The left column is sticky so a tall card keeps its heading in view.
 */
export function SettingsSection({ id, title, description, children }: { id: string; title: string; description: ReactNode; children: ReactNode }) {
  return (
    <section aria-labelledby={id} className="grid gap-x-10 gap-y-3 @4xl:grid-cols-[15rem_minmax(0,1fr)]">
      <div className="@4xl:sticky @4xl:top-6 @4xl:self-start @4xl:pt-3">
        <h2 id={id} className="text-title">
          {title}
        </h2>
        <p className="mt-1 text-ui text-pretty text-muted-foreground">{description}</p>
      </div>
      {/* As tall as its rows: a card with less in it than the words beside it does not stretch to their height. */}
      <div className="min-w-0 self-start divide-y divide-border/70 rounded-xl border bg-card shadow-xs">{children}</div>
    </section>
  )
}

/**
 * One setting in a section's card: the label and its explanation, and the control. `stacked` puts a wide control
 * (choice cards, an upload area) under the words instead of beside them.
 */
export function SettingRow({
  label,
  labelFor,
  labelId,
  description,
  children,
  stacked = false,
  className,
}: {
  label: ReactNode
  /** The control's id, so a click on the label reaches it. */
  labelFor?: string
  /** An id for the label, for controls named by aria-labelledby. */
  labelId?: string
  description?: ReactNode
  children: ReactNode
  stacked?: boolean
  className?: string
}) {
  return (
    <div className={cn("flex flex-wrap gap-x-6 gap-y-3 px-4 py-4", stacked ? "flex-col" : "items-center justify-between", className)}>
      <div className={cn("min-w-0", stacked ? "" : "flex-[1_1_16rem]")}>
        <label id={labelId} htmlFor={labelFor} className="text-body">
          {label}
        </label>
        {description && <div className="mt-0.5 max-w-prose text-ui text-pretty text-muted-foreground">{description}</div>}
      </div>
      <div className={cn("min-w-0", !stacked && "shrink-0")}>{children}</div>
    </div>
  )
}
