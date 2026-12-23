import { Checkbox as CheckboxPrimitive } from "@base-ui/react/checkbox"
import { Check, Minus } from "lucide-react"

import { cn } from "@/lib/utils"

/**
 * The one checkbox (Base UI): a 16px box (size-4), the input border at rest,
 * the orange primary fill with a white check when on, focus-ring. Replaces
 * the browser-drawn `<input type="checkbox" className="size-3.5 accent-primary">`.
 *
 * Wrap it with its text in a `<label>` (as the native ones were):
 *
 *   <label className="flex cursor-pointer items-center gap-2 text-body font-medium">
 *     <Checkbox checked={keepRooms} onCheckedChange={setKeepRooms} />
 *     <Trans>Rooms</Trans>
 *   </label>
 *
 * `onCheckedChange(checked: boolean)` replaces `onChange(e => e.target.checked)`.
 * On touch the box has a ~36px hit area (touch-target); give its label row
 * `pointer-coarse:min-h-10` so the whole row is a comfortable target.
 */
export function Checkbox({
  className,
  emphasis = "default",
  ...props
}: CheckboxPrimitive.Root.Props & {
  className?: string
  /**
   * "strong": a firmer unticked border on a solid fill, for boxes that sit on
   * a translucent bar (the print sheet's toolbar), where the default
   * outline nearly vanished, in dark mode most of all. Ticked looks the same.
   */
  emphasis?: "default" | "strong"
}) {
  return (
    <CheckboxPrimitive.Root
      data-slot="checkbox"
      className={cn(
        // touch-target: on a finger ~36px of hit area around the 16px box.
        "peer inline-flex size-4 shrink-0 cursor-pointer items-center justify-center rounded-[4px] border border-input bg-input/20 text-primary-foreground transition-colors outline-none focus-ring touch-target",
        "data-checked:border-primary data-checked:bg-primary data-indeterminate:border-primary data-indeterminate:bg-primary",
        "data-disabled:cursor-not-allowed data-disabled:opacity-50 aria-invalid:border-destructive dark:bg-input/30",
        emphasis === "strong" && "border-muted-foreground bg-background dark:bg-background",
        className,
      )}
      {...props}
    >
      <CheckboxPrimitive.Indicator
        data-slot="checkbox-indicator"
        className="flex items-center justify-center data-unchecked:hidden [&>svg]:size-3"
        render={(indicatorProps, state) => (
          <span {...indicatorProps}>
            {state.indeterminate ? <Minus strokeWidth={3} aria-hidden /> : <Check strokeWidth={3} aria-hidden />}
          </span>
        )}
      />
    </CheckboxPrimitive.Root>
  )
}
