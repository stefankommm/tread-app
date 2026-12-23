import * as React from "react"

import { cn } from "@/lib/utils"

/**
 * The data table: 36px single-line rows on hairlines, 13px muted heads at
 * 400. The first and last cells sit on --table-edge (16px; a Card sets its
 * own inset), so the columns line up with the page's or card's left edge.
 *
 * `stickyHeader`: the head row stays at the top of the page's scroller
 * while the rows scroll under it (the wrapper clips sideways instead of
 * scrolling, so the page is the scroller sticky works against).
 */
function Table({ className, stickyHeader = false, ...props }: React.ComponentProps<"table"> & { stickyHeader?: boolean }) {
  return (
    <div data-slot="table-container" className={cn("relative w-full", stickyHeader ? "overflow-x-clip" : "overflow-x-auto")}>
      <table
        data-slot="table"
        className={cn(
          "w-full caption-bottom text-body [&_tr>*:first-child]:ps-(--table-edge,--spacing(4)) [&_tr>*:last-child]:pe-(--table-edge,--spacing(4))",
          // The line under a stuck head is a shadow: a collapsed table's
          // borders stay behind when its head sticks.
          stickyHeader && "[&>thead]:sticky [&>thead]:top-0 [&>thead]:z-10 [&>thead]:bg-background [&>thead]:shadow-[inset_0_-1px_0_var(--color-border)] [&>thead_tr]:border-b-0",
          // In a Card, the stuck head takes the card's colour, not the page's.
          stickyHeader && "group-data-[slot=card]/card:[&>thead]:bg-card",
          className,
        )}
        {...props}
      />
    </div>
  )
}

function TableHeader({ className, ...props }: React.ComponentProps<"thead">) {
  return (
    <thead
      data-slot="table-header"
      className={cn("[&_tr]:border-b", className)}
      {...props}
    />
  )
}

function TableBody({ className, ...props }: React.ComponentProps<"tbody">) {
  return (
    <tbody
      data-slot="table-body"
      className={cn("[&_tr:last-child]:border-0", className)}
      {...props}
    />
  )
}

function TableFooter({ className, ...props }: React.ComponentProps<"tfoot">) {
  return (
    <tfoot
      data-slot="table-footer"
      className={cn(
        "border-t bg-muted/50 [&>tr]:last:border-b-0",
        className
      )}
      {...props}
    />
  )
}

function TableRow({ className, onClick, onKeyDown, tabIndex, ...props }: React.ComponentProps<"tr">) {
  // Rows across Clients/Rooms/Employees/Events navigate on click with no
  // keyboard path at all today. Tab now reaches a clickable row and Enter
  // activates it, with a focus ring to show where you are. Deliberately not
  // role="button": that would replace the row's native row/cell semantics
  // for screen readers navigating the table, trading one accessibility gap
  // for another. Space is left alone for the same reason — Enter matches
  // "this row behaves like a link", not full button conventions.
  const clickable = !!onClick
  return (
    <tr
      data-slot="table-row"
      tabIndex={clickable ? (tabIndex ?? 0) : tabIndex}
      onClick={onClick}
      onKeyDown={(e) => {
        onKeyDown?.(e)
        // Only Enter on the row itself: one bubbling up from a button or link
        // inside it (the row menu, a contact link) belongs to that control.
        if (e.defaultPrevented || e.key !== "Enter" || !onClick || e.target !== e.currentTarget) return
        e.preventDefault()
        onClick(e as unknown as React.MouseEvent<HTMLTableRowElement>)
      }}
      className={cn(
        "border-b border-border/70 transition-colors data-[state=selected]:bg-muted",
        clickable && "cursor-pointer hover:bg-foreground/[0.025] focus-ring-inset",
        className
      )}
      {...props}
    />
  )
}

/**
 * A click that started on a link or button inside a clickable row belongs to
 * that control, not to the row: a middle-click on a real link already opens
 * its tab, and the row opening one as well made two.
 */
function isFromRowControl(event: { target: EventTarget | null }): boolean {
  return event.target instanceof Element && event.target.closest("a, button") !== null
}

function TableHead({ className, ...props }: React.ComponentProps<"th">) {
  return (
    <th
      data-slot="table-head"
      className={cn(
        // font-normal: a th is bold by default (the browser's, not ours).
        "h-9 px-2 text-left align-middle text-ui font-normal text-muted-foreground whitespace-nowrap [&:has([role=checkbox])]:pr-0 [&>[role=checkbox]]:translate-y-[2px]",
        className
      )}
      {...props}
    />
  )
}

function TableCell({ className, ...props }: React.ComponentProps<"td">) {
  return (
    <td
      data-slot="table-cell"
      className={cn(
        "p-2 align-middle whitespace-nowrap [&:has([role=checkbox])]:pr-0 [&>[role=checkbox]]:translate-y-[2px]",
        className
      )}
      {...props}
    />
  )
}

function TableCaption({
  className,
  ...props
}: React.ComponentProps<"caption">) {
  return (
    <caption
      data-slot="table-caption"
      className={cn("text-muted-foreground mt-4 text-body", className)}
      {...props}
    />
  )
}

export {
  Table,
  TableHeader,
  TableBody,
  TableFooter,
  TableHead,
  TableRow,
  TableCell,
  TableCaption,
  isFromRowControl,
}
