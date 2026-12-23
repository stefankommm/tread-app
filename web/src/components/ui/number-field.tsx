// Ported in part from Siteplane UI (© 2026 Lukas van Uden, Siteplane UI License): see THIRD-PARTY-NOTICES.md.
import type { ReactNode } from "react"
import { NumberField as NumberFieldPrimitive } from "@base-ui/react/number-field"
import { Minus, Plus } from "lucide-react"

import { cn } from "@/lib/utils"

/**
 * A number with − and + (počet hostí, a quantity, a capacity, a repeat
 * count): Base UI NumberField in the sunk field-surface, the steppers joined
 * to its ends (Siteplane's split steppers, coss's anatomy). Arrow keys step
 * by `step` (Shift: `largeStep`, Alt: `smallStep`); the mouse wheel never
 * changes it. Numbers follow the UI locale ("1 250,5" in Slovak).
 *
 *   <NumberField
 *     aria-labelledby={labelId}
 *     value={guests}
 *     onValueChange={setGuests}
 *     min={1}
 *     unit={<Trans>hostí</Trans>}
 *   />
 *
 * Props: the Root's `value` (number | null), `defaultValue`,
 * `onValueChange(value, details)`, `min`, `max`, `step`, `smallStep`,
 * `largeStep`, `format` (Intl.NumberFormatOptions), `disabled`, `required`,
 * `name`, `id` (the input's, for a `<label htmlFor>`); `placeholder` and the
 * aria-label / -labelledby / -describedby / -invalid go to the input.
 * `className` sizes the group (w-32 by default; `w-full` to fill),
 * `inputClassName` the input. `icon`: a leading muted glyph; `unit`: trailing
 * muted words ("hostí", "€"). `steppers="none"` drops − and +.
 *
 * The input is a plain text box for assistive tech (role textbox, described
 * as "Číselné pole"), not a spinbutton: query it by its label.
 */
type NumberFieldProps = Pick<
  NumberFieldPrimitive.Root.Props,
  "value" | "defaultValue" | "onValueChange" | "min" | "max" | "step" | "smallStep" | "largeStep" | "format" | "disabled" | "required" | "name" | "id"
> &
  Pick<React.ComponentProps<"input">, "placeholder" | "aria-label" | "aria-labelledby" | "aria-describedby" | "aria-invalid"> & {
    className?: string
    inputClassName?: string
    icon?: ReactNode
    unit?: ReactNode
    steppers?: "split" | "none"
    /** What the value is ("distance before Tread"): names the steppers ("Increase distance before Tread"), so two
     * fields on one page do not give two buttons the same name. */
    label?: string
  }

// A hairline toward the input on each stepper (border-e / border-s below).
// Inside the field's clipped rim: a ring drawn outside would be cut, so it is drawn inside.
const STEPPER =
  "flex w-8 outline-none focus-ring-inset shrink-0 items-center justify-center border-(color:--field-rim) text-muted-foreground transition-colors hover:bg-foreground/5 hover:text-foreground active:bg-foreground/8 disabled:pointer-events-none disabled:opacity-50 pointer-coarse:w-10 [&_svg]:size-4"

export function NumberField({
  className,
  inputClassName,
  icon,
  unit,
  steppers = "split",
  label,
  value, defaultValue, onValueChange, min, max, step, smallStep, largeStep, format, disabled, required, name, id,
  // Only what the caller passed, so Base UI's own aria-* stay when unset.
  ...inputProps
}: NumberFieldProps) {
  return (
    <NumberFieldPrimitive.Root
      {...{ value, defaultValue, onValueChange, min, max, step, smallStep, largeStep, format, disabled, required, name, id }}
      locale="en-US"
      allowWheelScrub={false}
    >
      <NumberFieldPrimitive.Group className={cn("field-surface flex h-10 w-32 items-stretch overflow-hidden rounded-md sm:h-8", className)}>
        {steppers === "split" && (
          <NumberFieldPrimitive.Decrement aria-label={label ? `Decrease ${label}` : "Decrease"} className={cn(STEPPER, "border-e-(length:--hairline)")}>
            <Minus aria-hidden />
          </NumberFieldPrimitive.Decrement>
        )}
        {icon && <span className="flex items-center ps-2.5 text-muted-foreground [&_svg]:size-4">{icon}</span>}
        <NumberFieldPrimitive.Input
          aria-roledescription="Number field"
          {...inputProps}
          // The primitive sets the 16px touch size itself (14px with a mouse).
          className={cn(
            "min-w-0 flex-1 bg-transparent px-1 text-center text-base tabular-nums outline-none placeholder:text-muted-foreground pointer-fine:sm:text-body",
            inputClassName,
          )}
        />
        {unit && <span className="flex items-center pe-2.5 text-ui text-muted-foreground">{unit}</span>}
        {steppers === "split" && (
          <NumberFieldPrimitive.Increment aria-label={label ? `Increase ${label}` : "Increase"} className={cn(STEPPER, "border-s-(length:--hairline)")}>
            <Plus aria-hidden />
          </NumberFieldPrimitive.Increment>
        )}
      </NumberFieldPrimitive.Group>
    </NumberFieldPrimitive.Root>
  )
}
