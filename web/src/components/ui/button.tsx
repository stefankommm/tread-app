import { Button as ButtonPrimitive } from "@base-ui/react/button"
import { cva, type VariantProps } from "class-variance-authority"

import { Spinner } from "@/components/ui/spinner"
import { cn } from "@/lib/utils"

const buttonVariants = cva(
  "group/button inline-flex shrink-0 cursor-pointer items-center justify-center rounded-md border border-transparent bg-clip-padding text-body/relaxed font-medium whitespace-nowrap transition-all outline-none select-none focus-ring disabled:pointer-events-none disabled:opacity-50 aria-invalid:border-destructive aria-invalid:ring-2 aria-invalid:ring-destructive/20 dark:aria-invalid:border-destructive/50 dark:aria-invalid:ring-destructive/40 [&_svg]:pointer-events-none [&_svg]:shrink-0 [&_svg:not([class*='size-'])]:size-4",
  {
    variants: {
      variant: {
        // The bright orange is the app's accent, so the label is a deep warm ink, not white (white on orange-400/500
        // was 2.2-2.8:1). orange-950 measures 6.6:1 on orange-400 and 5.4:1 on orange-500 (9.2:1 on the hover's orange-300); hover lightens, pressed
        // settles on orange-500, so every state stays above 4.5:1, in both themes (the button looks the same in each).
        default:
          "border-0 bg-gradient-to-b from-orange-400 to-orange-500 text-orange-950 shadow-sm hover:from-orange-300 hover:to-orange-400 active:from-orange-500 active:to-orange-500",
        outline:
          "border-border hover:bg-input/50 hover:text-foreground aria-expanded:bg-muted aria-expanded:text-foreground dark:bg-input/30",
        secondary:
          "bg-secondary text-secondary-foreground hover:bg-secondary/80 aria-expanded:bg-secondary aria-expanded:text-secondary-foreground",
        ghost:
          "hover:bg-muted hover:text-foreground aria-expanded:bg-muted aria-expanded:text-foreground dark:hover:bg-muted/50",
        destructive:
          "bg-destructive/10 text-destructive hover:bg-destructive/20 [--focus-ring-color:var(--destructive)] dark:bg-destructive/20 dark:hover:bg-destructive/30",
        // The solid red gradient: only the confirm button of an irreversible
        // action (ConfirmDialog tone="destructive": Delete). Same shape as the
        // orange primary, red instead.
        danger:
          "border-0 bg-gradient-to-b from-red-500 to-red-600 text-white shadow-sm hover:from-red-600 hover:to-red-700 [--focus-ring-color:var(--destructive)]",
        // Amber outline: reversible but impactful (ConfirmDialog tone="caution":
        // archive, cancel a booking, turn off a link, overwrite), and the
        // header entry point for a reversible archive.
        warning:
          "border-amber-500/40 text-amber-700 hover:bg-amber-500/10 hover:text-amber-700 dark:text-amber-300 dark:hover:text-amber-300",
        // A quiet red text action next to a primary one (UnsavedChangesDialog's
        // Discard, "Remove cover" inside a card). Never a page-header button.
        "ghost-destructive":
          "text-destructive hover:bg-destructive/10 hover:text-destructive aria-expanded:bg-muted aria-expanded:text-foreground dark:hover:bg-muted/50",
        // Calm link (round 5): foreground words, a faint underline that firms up on hover.
        link: "text-foreground underline decoration-border underline-offset-2 hover:decoration-current",
      },
      size: {
        // Desktop 32px (sm 28, lg 36); on a coarse pointer every size is at
        // least 36px and grows its hit area to 40+ (touch-target, index.css).
        default:
          "h-8 gap-1.5 px-2.5 text-body/relaxed touch-target pointer-coarse:h-9 has-data-[icon=inline-end]:pr-1.5 has-data-[icon=inline-start]:pl-1.5 [&_svg:not([class*='size-'])]:size-3.5",
        xs: "h-6 gap-1 rounded-sm px-2 text-caption touch-target has-data-[icon=inline-end]:pr-1.5 has-data-[icon=inline-start]:pl-1.5 [&_svg:not([class*='size-'])]:size-2.5",
        sm: "h-7 gap-1 px-2 text-body/relaxed touch-target pointer-coarse:h-9 has-data-[icon=inline-end]:pr-1.5 has-data-[icon=inline-start]:pl-1.5 [&_svg:not([class*='size-'])]:size-3",
        lg: "h-9 gap-1.5 px-3 text-body/relaxed pointer-coarse:h-10 has-data-[icon=inline-end]:pr-2 has-data-[icon=inline-start]:pl-2 [&_svg:not([class*='size-'])]:size-4",
        // The small icon sizes carry `touch-target` (index.css): on a coarse
        // pointer an invisible ::after grows the hit area by 0.5rem a side
        // without changing the look. Callers never add it by hand. icon-sm
        // and icon are 36px on coarse pointers. A caller's `absolute` still wins
        // over touch-target's `position: relative` (utility order).
        icon: "size-8 touch-target pointer-coarse:size-9 [&_svg:not([class*='size-'])]:size-4",
        "icon-xs": "size-6 rounded-sm touch-target [&_svg:not([class*='size-'])]:size-2.5",
        "icon-sm": "size-7 touch-target pointer-coarse:size-9 [&_svg:not([class*='size-'])]:size-3.5",
        "icon-lg": "size-9 [&_svg:not([class*='size-'])]:size-4",
      },
    },
    defaultVariants: {
      variant: "default",
      size: "default",
    },
  }
)

/**
 * The one button (Base UI Button + the variants above).
 *
 * `loading`: busy, not unavailable (Siteplane's Button). It ignores clicks
 * and Enter but stays focusable (Base UI `focusableWhenDisabled`, so
 * aria-disabled instead of `disabled`), keeps its fill and its width, and
 * shows a centred spinner in place of its label. The label stays in the
 * accessible name (only its colour goes); `aria-busy` says it is working.
 *
 *   <Button type="submit" loading={isPending}>Save</Button>
 */
function Button({
  className,
  variant = "default",
  size = "default",
  loading = false,
  disabled,
  focusableWhenDisabled,
  children,
  ...props
}: ButtonPrimitive.Props & VariantProps<typeof buttonVariants> & { loading?: boolean }) {
  return (
    <ButtonPrimitive
      data-slot="button"
      data-variant={variant ?? undefined}
      data-loading={loading || undefined}
      aria-busy={loading || undefined}
      disabled={disabled || loading}
      focusableWhenDisabled={focusableWhenDisabled || loading}
      className={cn(buttonVariants({ variant, size }), loading && "relative", className)}
      {...props}
    >
      {loading ? (
        <>
          {/* Transparent, not hidden: the label keeps the width and the name. */}
          <span className="contents text-transparent [&_svg]:invisible">{children}</span>
          <Spinner aria-hidden role={undefined} aria-label={undefined} className="absolute inset-0 m-auto size-4" />
        </>
      ) : (
        children
      )}
    </ButtonPrimitive>
  )
}

export { Button, buttonVariants }
