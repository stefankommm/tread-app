import type { ReactNode } from "react"
import { ChevronDown, ChevronUp, ChevronsUpDown } from "lucide-react"

import { TableHead } from "@/components/ui/table"
import { cn } from "@/lib/utils"

/**
 * Sortable column heads (Siteplane's table head pill): the head's words are
 * a 28px button with a 16px chevron, muted until it is the sorted column,
 * a grey tint on hover. The button bleeds 8px each side, so its words stay
 * on the column's edge.
 *
 * SortableHead is the whole head cell, with `aria-sort` (ascending,
 * descending, none) for screen readers:
 *
 *   <SortableHead label={<Trans>Client</Trans>} direction={sortBy === "name" ? dir : null} onSort={() => sort("name")} />
 *
 * `align="end"` right-aligns a number column and puts the chevron first.
 * SortHeader is the older button alone, for a head cell built elsewhere
 * (a column definition's `header`).
 */
const BUTTON =
  "-mx-2 inline-flex h-7 items-center gap-1 rounded-md px-2 text-muted-foreground transition-colors outline-none hover:bg-muted/60 focus-ring-inset data-[active=true]:text-foreground [&_svg]:size-4 [&_svg]:shrink-0"

function SortIcon({ direction }: { direction: "asc" | "desc" | null }) {
  if (direction === "asc") return <ChevronUp aria-hidden />
  if (direction === "desc") return <ChevronDown aria-hidden />
  return <ChevronsUpDown aria-hidden />
}

export function SortableHead({
  label,
  direction,
  onSort,
  align = "start",
  className,
}: {
  label: ReactNode
  direction: "asc" | "desc" | null
  onSort: () => void
  align?: "start" | "end"
  className?: string
}) {
  const ariaSort = direction === "asc" ? "ascending" : direction === "desc" ? "descending" : "none"
  return (
    <TableHead aria-sort={ariaSort} className={cn(align === "end" && "text-right", className)}>
      <button type="button" data-active={direction !== null} className={BUTTON} onClick={onSort}>
        {align === "end" && <SortIcon direction={direction} />}
        {label}
        {align === "start" && <SortIcon direction={direction} />}
      </button>
    </TableHead>
  )
}

/** A sortable column header's button: the label, and a chevron for the active column's direction. */
export function SortHeader({
  label,
  active,
  direction,
  onClick,
}: {
  label: ReactNode
  active: boolean
  direction: "asc" | "desc"
  onClick: () => void
}) {
  return (
    <button type="button" data-active={active} className={BUTTON} onClick={onClick}>
      {label}
      <SortIcon direction={active ? direction : null} />
    </button>
  )
}
