// Ported in part from Siteplane UI (© 2026 Lukas van Uden, Siteplane UI License): see THIRD-PARTY-NOTICES.md.
import type { ComponentProps, ReactNode } from "react"

import { EmptySlot } from "@/components/ui/empty-slot"
import { cn } from "@/lib/utils"

/**
 * The empty state, as parts (shadcn's empty with Siteplane's sizes) or as
 * the prop-based EmptyState below. Copy: "No {things} yet" for an empty
 * record list, "No {things} found" for an empty search, no full stop.
 *
 *   <Empty size="lg" variant="dashed">
 *     <EmptyHeader>
 *       <EmptyMedia variant="tile"><DoorOpen /></EmptyMedia>
 *       <EmptyTitle>No rooms yet</EmptyTitle>
 *       <EmptyDescription>Add the rooms you rent out.</EmptyDescription>
 *     </EmptyHeader>
 *     <EmptyContent><Button …>Add room</Button></EmptyContent>
 *   </Empty>
 *
 * Empty: size sm (32px above and below, 16px gaps; the default) or lg (64px,
 * 24px gaps, a whole page); variant dashed draws a dashed rounded edge.
 * EmptyMedia: `icon` a bare 20px muted glyph (the default), `tile` a 16px
 * glyph on a 32px grey tile. EmptyTitle is the section-title role,
 * EmptyDescription muted body, EmptyContent the actions in a wrapping row.
 */
function Empty({ className, size = "sm", variant = "default", ...props }: ComponentProps<"div"> & { size?: "sm" | "lg"; variant?: "default" | "dashed" }) {
  return (
    <div
      data-slot="empty"
      data-size={size}
      className={cn(
        "flex w-full min-w-0 flex-col items-center justify-center px-8 text-center max-sm:px-6",
        size === "lg" ? "gap-6 py-16" : "gap-4 py-8",
        variant === "dashed" && "rounded-xl border border-dashed",
        className,
      )}
      {...props}
    />
  )
}

function EmptyHeader({ className, ...props }: ComponentProps<"div">) {
  return <div data-slot="empty-header" className={cn("flex max-w-sm flex-col items-center gap-1", className)} {...props} />
}

function EmptyMedia({ className, variant = "icon", ...props }: ComponentProps<"div"> & { variant?: "icon" | "tile" }) {
  return (
    <div
      data-slot="empty-media"
      data-variant={variant}
      className={cn(
        "mb-2 flex shrink-0 items-center justify-center text-muted-foreground [&_svg]:shrink-0",
        variant === "tile" ? "size-8 rounded-md bg-muted [&_svg]:size-4" : "[&_svg]:size-5",
        className,
      )}
      {...props}
    />
  )
}

function EmptyTitle({ className, ...props }: ComponentProps<"p">) {
  return <p data-slot="empty-title" className={cn("text-title", className)} {...props} />
}

function EmptyDescription({ className, ...props }: ComponentProps<"p">) {
  return <p data-slot="empty-description" className={cn("max-w-sm text-body text-balance text-muted-foreground", className)} {...props} />
}

function EmptyContent({ className, ...props }: ComponentProps<"div">) {
  return <div data-slot="empty-content" className={cn("flex flex-wrap justify-center gap-2", className)} {...props} />
}

/**
 * The one-call empty state on the parts: the icon on a grey tile, the
 * title, the description, the action. `size="lg"` for a whole page.
 * `inline` is the compact form for a section inside a page (a rail, a list
 * region): a single dashed line instead of a block, the static neutral
 * EmptySlot.
 */
function EmptyState({
  icon,
  title,
  description,
  action,
  className,
  size = "sm",
  inline = false,
}: {
  icon?: ReactNode
  title: ReactNode
  description?: ReactNode
  action?: ReactNode
  className?: string
  size?: "sm" | "lg"
  inline?: boolean
}) {
  if (inline) {
    return (
      <EmptySlot as="div" tone="neutral" icon={icon} className={className}>
        <span>{title}</span>
        {action}
      </EmptySlot>
    )
  }
  return (
    <Empty size={size} className={className}>
      <EmptyHeader>
        {icon && <EmptyMedia variant="tile">{icon}</EmptyMedia>}
        <EmptyTitle>{title}</EmptyTitle>
        {description && <EmptyDescription>{description}</EmptyDescription>}
      </EmptyHeader>
      {action && <EmptyContent>{action}</EmptyContent>}
    </Empty>
  )
}

export { Empty, EmptyHeader, EmptyMedia, EmptyTitle, EmptyDescription, EmptyContent, EmptyState }
