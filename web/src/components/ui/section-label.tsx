import type { ComponentProps, ReactNode } from "react"
import { cn } from "@/lib/utils"

/*
 * Three heading roles below a page's h1, no more:
 *
 *   SectionTitle  a section of a page's main column ("Upcoming 3", "Past",
 *                 "Photos"): text-title, foreground, an optional muted
 *                 count after it. CardTitle is the same role inside a Card.
 *   SectionLabel  the heading above a block inside a column or an aside ("Client", "Rooms", "Upcoming
 *                 events", "Past · 12 events"): sentence case, text-body,
 *                 regular, muted.
 *   FieldCaption  the small label above ONE value (a KPI, "Next" / "Last" in
 *                 a table cell, "Company" over a name, a stat under its
 *                 number): text-caption, regular, sentence case, muted. No
 *                 colour, no caps (round 5, calm).
 *
 * Retired: the 12px uppercase tracking-wider eyebrow at muted/70 as a block
 * heading (small, faint and shouting at once, ~2.7:1), and the uppercase,
 * tinted FieldCaption (three signals on a label the picture already says).
 */

/**
 * The heading above a block of a detail page ("Client", "Rooms", "Notes").
 * Sentence case at full muted contrast: the old 11px uppercase, letterspaced
 * label at 70% muted was small, faint and shouting at once (~2.7:1).
 */
/** A section of a page's main column, with an optional muted count after it. */
export function SectionTitle({ className, count, children, render: Tag = "h2", ...props }: ComponentProps<"h2"> & { count?: ReactNode; render?: "h2" | "h3" }) {
  return (
    <Tag className={cn("flex items-baseline gap-2 text-title", className)} {...props}>
      {children}
      {count != null && <span className="text-body font-normal text-muted-foreground tabular-nums">{count}</span>}
    </Tag>
  )
}

export function SectionLabel({ className, render: Tag = "h2", ...props }: ComponentProps<"h2"> & { render?: "h2" | "h3" | "p" | "div" | "span" }) {
  return <Tag className={cn("select-none text-body text-muted-foreground", className)} {...props} />
}

/**
 * The small label above a single value: "Avg event length" over a KPI,
 * "Next" over a date, "Company" over a name. Muted, regular, sentence case.
 */
export function FieldCaption({ className, render: Tag = "p", ...props }: ComponentProps<"p"> & { render?: "p" | "span" | "div" | "dt" }) {
  return <Tag className={cn("text-caption text-muted-foreground", className)} {...props} />
}
