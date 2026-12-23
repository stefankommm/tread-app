import * as React from "react"
import { Input as InputPrimitive } from "@base-ui/react/input"

import { cn } from "@/lib/utils"

/**
 * The text field: a sunk `field-surface` (index.css), focused by a 1px inset
 * line, invalid (`aria-invalid`) by the same line in red.
 *
 * `variant="soft"`: rests on a grey fill with no rim and turns white when
 * focused, for a field whose empty placeholder must not read as a value
 * already set.
 */
function Input({
  className,
  type,
  variant = "default",
  ...props
}: React.ComponentProps<"input"> & { variant?: "default" | "soft" }) {
  return (
    <InputPrimitive
      type={type}
      data-slot="input"
      // No field in the app is a credential: password managers stay out.
      autoComplete="off"
      data-1p-ignore=""
      data-lpignore="true"
      data-bwignore=""
      data-form-type="other"
      className={cn(
        // 16px text (`text-base`) on touch screens at every width, because
        // iOS zooms the page on focus below that threshold, and a phone held
        // sideways is 844px wide (past `md`). The dense 14px desktop size is
        // gated on a fine pointer (a mouse), not on the width. Phones also get
        // a 40px field (h-10) so the target is tappable; from `sm` the 32px
        // desktop control height (index.css). Keep this in step with Textarea.
        // Callers: never put a bare `text-*` size on an Input; use
        // `pointer-fine:` or `sm:` if a dense field must be smaller.
        "h-10 w-full min-w-0 rounded-md px-2.5 py-0.5 text-base sm:h-8 pointer-fine:sm:text-body/relaxed outline-none file:inline-flex file:h-6 file:border-0 file:bg-transparent file:text-body/relaxed file:font-medium file:text-foreground placeholder:text-muted-foreground disabled:pointer-events-none",
        variant === "soft" ? "field-surface-soft" : "field-surface",
        className
      )}
      {...props}
    />
  )
}

export { Input }
