// Ported in part from Siteplane UI (© 2026 Lukas van Uden, Siteplane UI License): see THIRD-PARTY-NOTICES.md.
import { mergeProps } from "@base-ui/react/merge-props"
import { useRender } from "@base-ui/react/use-render"
import { cva, type VariantProps } from "class-variance-authority"

import { cn } from "@/lib/utils"

/**
 * A short label beside a name: a kind, a role, "Shared", "Archived".
 * Siteplane's badge: 6px corners (rounded-md, not a pill), weight 400,
 * tabular figures, a 12px glyph.
 *
 *   <Badge variant="outline">…</Badge>             the neutral chip
 *   <Badge variant="neutral" size="md">…</Badge>   a white chip (Tag uses it)
 *   <Badge variant="outline" render={<button />}>  a chip that opens a menu;
 *     a trailing <ChevronDown data-icon="inline-end" /> turns while it's open
 *
 * size: xs 20px (the default, today's height), sm 22px, md 24px (text-ui).
 * variant: outline (hairline edge, foreground words), neutral (the same on
 * the card colour), secondary (grey fill, muted words), ghost. State is never
 * a tinted badge (SYSTEM.md): put a StateDot or a coloured glyph beside
 * neutral words instead.
 */
const badgeVariants = cva(
  // focus-ring only shows when a Badge is rendered as a control
  // (render={<button />}); on the usual span it never matches.
  "group/badge inline-flex w-fit shrink-0 items-center justify-center gap-1 overflow-hidden rounded-md border border-transparent font-normal whitespace-nowrap tabular-nums transition-colors outline-none focus-ring [&>svg]:pointer-events-none [&>svg]:size-3 has-data-[icon=inline-end]:pe-1 has-data-[icon=inline-start]:ps-1 [&>[data-icon=inline-end]]:transition-transform data-popup-open:[&>[data-icon=inline-end]]:rotate-180 aria-expanded:[&>[data-icon=inline-end]]:rotate-180",
  {
    variants: {
      variant: {
        outline:
          "border-border bg-transparent text-foreground [a]:hover:bg-muted/60 [button]:hover:bg-muted/60 data-popup-open:bg-muted/60",
        neutral: "border-border bg-card text-foreground",
        secondary: "bg-muted text-muted-foreground",
        ghost:
          "hover:bg-muted hover:text-muted-foreground dark:hover:bg-muted/50",
        // Legacy tints, kept so no caller changes colour silently; wave 2 of
        // round 14 moves the callers to outline/neutral and a state mark.
        default: "bg-primary text-primary-foreground [a]:hover:bg-primary/80",
        destructive:
          "bg-destructive/10 text-destructive dark:bg-destructive/20 [a]:hover:bg-destructive/20",
        success:
          "bg-success/10 text-success dark:bg-success/20 [a]:hover:bg-success/20",
        warning:
          "bg-warning/10 text-warning dark:bg-warning/20 [a]:hover:bg-warning/20",
        info:
          "bg-info/10 text-info dark:bg-info/20 [a]:hover:bg-info/20",
        link: "text-primary underline-offset-4 hover:underline",
      },
      size: {
        xs: "h-5 px-1.5 text-caption",
        sm: "h-5.5 px-1.5 text-caption",
        md: "h-6 px-2 text-ui",
      },
    },
    defaultVariants: {
      variant: "default",
      size: "xs",
    },
  }
)

function Badge({
  className,
  variant = "default",
  size = "xs",
  render,
  ...props
}: useRender.ComponentProps<"span"> & VariantProps<typeof badgeVariants>) {
  return useRender({
    defaultTagName: "span",
    props: mergeProps<"span">(
      {
        className: cn(badgeVariants({ variant, size }), className),
      },
      props
    ),
    render,
    state: {
      slot: "badge",
      variant,
      size,
    },
  })
}

export { Badge, badgeVariants }
