import { cva, type VariantProps } from "class-variance-authority"
import { Toggle as TogglePrimitive } from "@base-ui/react/toggle"

import { cn } from "@/lib/utils"

const toggleVariants = cva(
  "group/toggle inline-flex items-center justify-center gap-1 rounded-md text-body font-medium whitespace-nowrap transition-all outline-none hover:bg-muted hover:text-foreground focus-ring disabled:pointer-events-none disabled:opacity-50 aria-invalid:border-destructive aria-invalid:ring-destructive/20 aria-pressed:bg-muted data-pressed:bg-muted dark:aria-invalid:ring-destructive/40 [&_svg]:pointer-events-none [&_svg]:shrink-0 [&_svg:not([class*='size-'])]:size-3.5",
  {
    variants: {
      variant: {
        default: "bg-transparent",
        outline: "border border-input bg-transparent hover:bg-muted",
        // One option of a segmented control (ToggleGroup variant="segmented"):
        // no fill of its own, pressed or not. The group draws the track and
        // the raised pill that slides under the pressed item; the item only
        // turns its words from muted to foreground.
        segmented:
          "text-muted-foreground hover:bg-transparent hover:text-foreground aria-pressed:bg-transparent data-pressed:bg-transparent aria-pressed:text-foreground data-pressed:text-foreground",
      },
      size: {
        default: "h-8 min-w-8 px-2",
        sm: "h-7 min-w-7 rounded-[min(var(--radius-md),8px)] px-1.5 text-caption [&_svg:not([class*='size-'])]:size-3",
        lg: "h-9 min-w-9 px-2",
      },
    },
    defaultVariants: {
      variant: "default",
      size: "default",
    },
  }
)

function Toggle({
  className,
  variant = "default",
  size = "default",
  ...props
}: TogglePrimitive.Props &
  VariantProps<typeof toggleVariants>) {
  return (
    <TogglePrimitive
      data-slot="toggle"
      className={cn(toggleVariants({ variant, size, className }))}
      {...props}
    />
  )
}

export { Toggle, toggleVariants }
