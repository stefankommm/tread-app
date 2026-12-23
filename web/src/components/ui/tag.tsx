// Ported in part from Siteplane UI (© 2026 Lukas van Uden, Siteplane UI License): see THIRD-PARTY-NOTICES.md.
import type { ComponentProps, ReactNode } from "react"
import { X } from "lucide-react"

import { Badge, badgeVariants } from "@/components/ui/badge"
import { cn } from "@/lib/utils"

/**
 * A wrapping row of things by name (the rooms in a clash band, a day's
 * rooms, cancel reasons): Siteplane's tag group at its sm size, as our
 * neutral md Badge (24px, 6px corners, text-ui at 400). A long name
 * truncates; give it `title` so the whole name is a hover away.
 *
 *   <TagGroup aria-label={t`Rooms`}>
 *     <Tag title={room.name}>{room.name}</Tag>
 *     <Tag onRemove={() => drop(id)} removeLabel={t`Remove ${name}`}>{name}</Tag>
 *   </TagGroup>
 *
 * `onRemove` needs `removeLabel` (the X's accessible name). A tag you can
 * pick (a toggle) is the caller's own button with `tagClass`:
 *
 *   <button type="button" aria-pressed={on} className={tagClass}>…</button>
 */
export function TagGroup({ className, ...props }: ComponentProps<"ul">) {
  return <ul role="list" data-slot="tag-group" className={cn("flex flex-wrap gap-1.5", className)} {...props} />
}

type TagProps = {
  children: ReactNode
  title?: string
  className?: string
} & ({ onRemove?: undefined; removeLabel?: undefined } | { onRemove: () => void; removeLabel: string })

export function Tag({ children, title, className, onRemove, removeLabel }: TagProps) {
  return (
    <li data-slot="tag" className="flex max-w-full min-w-0">
      {/* overflow-visible: the X's touch-target reaches past the chip. */}
      <Badge variant="neutral" size="md" title={title} className={cn("max-w-full min-w-0 overflow-visible", className)}>
        <span className="truncate">{children}</span>
        {onRemove && (
          <button
            type="button"
            aria-label={removeLabel}
            onClick={onRemove}
            className="-me-1 flex size-4 shrink-0 items-center justify-center rounded-chip text-muted-foreground outline-none hover:text-foreground focus-ring touch-target [&_svg]:size-3"
          >
            <X aria-hidden />
          </button>
        )}
      </Badge>
    </li>
  )
}

/** A selectable tag the caller renders (a toggle button): pressed, its edge darkens on a grey fill. */
export const tagClass = cn(
  badgeVariants({ variant: "neutral", size: "md" }),
  "max-w-full min-w-0 cursor-pointer hover:bg-muted/60 aria-pressed:border-foreground/25 aria-pressed:bg-muted data-pressed:border-foreground/25 data-pressed:bg-muted",
)
