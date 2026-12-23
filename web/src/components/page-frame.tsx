import type { ReactNode } from "react"

import { cn } from "@/lib/utils"

/**
 * Every view of the main window is a PageFrame: the 48px PageHeader, an optional PageToolbar, and the body.
 *
 *   <PageFrame header={<PageHeader title="Calendar" actions={…} />} toolbar={<PageToolbar>…</PageToolbar>}>
 *     …
 *   </PageFrame>
 *
 * Body: `scroll` (default) makes it the page's scroller; pass `scroll={false}` when the body manages its own
 * scrolling (a month grid that fills the height, a split view with its own columns): it is then a
 * `flex min-h-0 flex-1 flex-col` box its child can fill. The body is `relative`, so an overlay can cover it.
 */
export function PageFrame({
  header,
  toolbar,
  children,
  scroll = true,
  className,
  bodyClassName,
}: {
  header: ReactNode
  toolbar?: ReactNode
  children: ReactNode
  scroll?: boolean
  className?: string
  bodyClassName?: string
}) {
  return (
    <div className={cn("flex h-full min-h-0 flex-col", className)}>
      {header}
      {toolbar}
      <div className={cn("relative min-h-0 flex-1", scroll ? "scroll-y-stable" : "flex flex-col", bodyClassName)}>{children}</div>
    </div>
  )
}

/**
 * The 48px header of a view: the title (the sidebar's label, as the h1), and optionally things before it (a pager),
 * a caption after it, something held at the true centre (a Month | Week switch), and actions on the right.
 *
 *   <PageHeader title="Today" actions={<ConnectionBadge … />} />
 *   <PageHeader leading={<Pager … />} title="November 2026" center={<ViewSwitch … />} />
 *
 * The header is a window drag region in the desktop shell (data-drag-region): pressing on its empty parts moves the
 * window and a double-click zooms it. Buttons and links inside it stay buttons; mark anything else interactive with
 * data-no-drag.
 */
export function PageHeader({
  title,
  caption,
  leading,
  center,
  actions,
  className,
}: {
  title: ReactNode
  caption?: ReactNode
  leading?: ReactNode
  center?: ReactNode
  actions?: ReactNode
  className?: string
}) {
  return (
    <header
      data-drag-region
      className={cn(
        "z-header grid h-12 shrink-0 items-center gap-3 border-b bg-background/95 px-4 backdrop-blur select-none",
        center ? "grid-cols-[minmax(0,1fr)_auto_minmax(min-content,1fr)]" : "grid-cols-[minmax(0,1fr)_auto]",
        className,
      )}
    >
      <div className="flex min-w-0 items-center gap-1">
        {leading}
        <h1 className="truncate text-title">{title}</h1>
        {caption && <span className="ml-2 truncate text-ui text-muted-foreground tabular-nums">{caption}</span>}
      </div>
      {center && <div className="flex justify-center">{center}</div>}
      <div className="flex min-w-0 items-center justify-end gap-2">{actions}</div>
    </header>
  )
}

/**
 * The row under the header for a view's filters, period pager and switches. It wraps instead of overflowing and
 * stays put while the body scrolls. `end` is right-aligned, in muted body text (a count, a trailing toggle).
 */
export function PageToolbar({ children, end, className }: { children?: ReactNode; end?: ReactNode; className?: string }) {
  return (
    <div className={cn("flex shrink-0 flex-wrap items-center gap-2 border-b px-4 py-2", className)}>
      {children}
      {end != null && <div className="ml-auto flex items-center gap-2 text-body text-muted-foreground">{end}</div>}
    </div>
  )
}
