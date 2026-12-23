import type { ComponentProps } from "react"
import { ChevronDown } from "lucide-react"

import { cn } from "@/lib/utils"

/**
 * A short fixed choice (a unit, a VAT rate, a currency) as the browser's own
 * select, dressed like Input (the sunk field-surface, a 1px inset focus line):
 * 40px on phones (16px text, so iOS doesn't zoom), 32px from sm, and the
 * phone's native picker on touch. `className` sizes the
 * wrapper; every other prop goes to the <select>.
 */
export function NativeSelect({ className, ...props }: ComponentProps<"select">) {
  return (
    <div className={cn("relative w-full min-w-0", className)}>
      <select
        data-slot="native-select"
        className="h-10 w-full min-w-0 cursor-pointer appearance-none truncate rounded-md field-surface py-0.5 pr-8 pl-2.5 text-base outline-none sm:h-8 pointer-fine:sm:text-body/relaxed"
        {...props}
      />
      <ChevronDown aria-hidden className="pointer-events-none absolute top-1/2 right-2.5 size-4 -translate-y-1/2 text-muted-foreground" />
    </div>
  )
}
