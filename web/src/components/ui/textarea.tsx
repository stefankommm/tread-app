import * as React from "react"

import { cn } from "@/lib/utils"

/**
 * The multi-line field: Input's sunk field-surface, growing with its text
 * (field-sizing-content) from 64px.
 */
function Textarea({ className, ...props }: React.ComponentProps<"textarea">) {
  return (
    <textarea
      data-slot="textarea"
      className={cn(
        // Same anti-zoom rule as Input: 16px (`text-base`) on touch screens
        // at every width; the dense desktop sizes only with a fine pointer.
        // The sunk field-surface (index.css), as Input.
        "flex field-sizing-content min-h-16 w-full resize-none rounded-md field-surface px-2.5 py-2 text-base pointer-fine:sm:text-body/relaxed outline-none placeholder:text-muted-foreground",
        className
      )}
      {...props}
    />
  )
}

export { Textarea }
