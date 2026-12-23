import { cva, type VariantProps } from "class-variance-authority"

import { cn } from "@/lib/utils"

const kbdVariants = cva(
  "bg-muted text-muted-foreground pointer-events-none inline-flex w-fit items-center justify-center gap-1 rounded-sm px-1 font-sans font-medium select-none [&_svg:not([class*='size-'])]:size-3 [[data-slot=tooltip-content]_&]:bg-background/20 [[data-slot=tooltip-content]_&]:text-background dark:[[data-slot=tooltip-content]_&]:bg-background/10",
  {
    variants: {
      size: {
        default: "h-5 min-w-5 text-caption",
        // Compact keyboard-shortcut legends (calendar/reports/gantt help popovers).
        sm: "h-4 min-w-4 text-caption",
      },
    },
    defaultVariants: {
      size: "default",
    },
  }
)

function Kbd({
  className,
  size = "default",
  ...props
}: React.ComponentProps<"kbd"> & VariantProps<typeof kbdVariants>) {
  return (
    <kbd
      data-slot="kbd"
      className={cn(kbdVariants({ size }), className)}
      {...props}
    />
  )
}

/**
 * Keys pressed together or in turn, spaced as one hint: the palette's footer
 * ("↑ ↓ to move, ↵ to open"), a menu item's shortcut.
 *
 *   <KbdGroup><Kbd>⌘</Kbd><Kbd>K</Kbd></KbdGroup>
 */
function KbdGroup({ className, ...props }: React.ComponentProps<"kbd">) {
  return (
    <kbd
      data-slot="kbd-group"
      className={cn("inline-flex items-center gap-1", className)}
      {...props}
    />
  )
}

export { Kbd, KbdGroup }
