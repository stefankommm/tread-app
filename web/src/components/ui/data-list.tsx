// Ported in part from Siteplane UI (© 2026 Lukas van Uden, Siteplane UI License): see THIRD-PARTY-NOTICES.md.
import type { ComponentProps } from "react"

import { cn } from "@/lib/utils"

/**
 * Facts as label and value (a record's aside, the day sheet, the audit
 * lines), as a description list. Horizontal (the default): labels share one
 * muted column, as wide as the widest up to 40% of the list, values beside
 * them. Vertical: each label over its value. Long labels and values wrap.
 * Everything at 400.
 *
 *   <DataList>
 *     <DataListItem>
 *       <DataListLabel><Trans>Guests</Trans></DataListLabel>
 *       <DataListValue>120</DataListValue>
 *     </DataListItem>
 *   </DataList>
 *
 * `dividers` draws a hairline between items, 12px above and below it.
 *
 * An inline PhoneLink in a value keeps the line's height on touch too (its 32px
 * minimum made that line twice as tall as the rest): its hit area grows
 * 10px up and down instead, so the target is still 40px.
 */
function DataList({
  className,
  orientation = "horizontal",
  dividers = false,
  ...props
}: ComponentProps<"dl"> & { orientation?: "horizontal" | "vertical"; dividers?: boolean }) {
  return (
    <dl
      data-slot="data-list"
      data-orientation={orientation}
      className={cn(
        "text-body",
        // Each item is a subgrid row of the label column (horizontal), or a
        // one-column grid, label over value, 4px apart (vertical).
        orientation === "horizontal" ? "grid grid-cols-[fit-content(40%)_minmax(0,1fr)] gap-x-4 gap-y-3" : "flex flex-col gap-3 *:gap-y-1",
        // Divided items carry their own 12px, so the list's row gap goes.
        dividers && "gap-y-0 divide-y *:py-3 *:first:pt-0 *:last:pb-0",
        className,
      )}
      {...props}
    />
  )
}

/** One fact: a DataListLabel and its DataListValue. */
function DataListItem({ className, ...props }: ComponentProps<"div">) {
  return (
    <div
      data-slot="data-list-item"
      className={cn("col-span-2 grid grid-cols-subgrid", className)}
      {...props}
    />
  )
}

function DataListLabel({ className, ...props }: ComponentProps<"dt">) {
  return <dt data-slot="data-list-label" className={cn("text-muted-foreground", className)} {...props} />
}

// A descendant selector, so it outranks PhoneLink's own pointer-coarse
// sizes. align-top: the link's box sits on the line's top instead of
// lifting it by its glyph's baseline.
const PHONE_IN_LINE = [
  "[&_[data-slot=phone-link][data-variant=inline]]:align-top",
  "pointer-coarse:[&_[data-slot=phone-link][data-variant=inline]]:min-h-0",
  "pointer-coarse:[&_[data-slot=phone-link][data-variant=inline]]:after:-top-2.5",
  "pointer-coarse:[&_[data-slot=phone-link][data-variant=inline]]:after:-bottom-2.5",
].join(" ")

function DataListValue({ className, ...props }: ComponentProps<"dd">) {
  return <dd data-slot="data-list-value" className={cn("min-w-0 break-words", PHONE_IN_LINE, className)} {...props} />
}

export { DataList, DataListItem, DataListLabel, DataListValue }
