import { Switch as SwitchPrimitive } from "@base-ui/react/switch"

import { cn } from "@/lib/utils"

/**
 * The one on/off switch (Base UI), the look the share dialog introduced: a
 * 36x20px track (w-8 h-4.5) in the input colour, orange primary when on, a
 * 15.75px thumb, focus-ring. For a setting that applies at once (or on the
 * dialog's save); a choice inside a form list is a Checkbox.
 *
 *   <Switch checked={includeNotes} onCheckedChange={setIncludeNotes} aria-labelledby={labelId} />
 */
export function Switch({ className, ...props }: SwitchPrimitive.Root.Props & { className?: string }) {
  return (
    <SwitchPrimitive.Root
      data-slot="switch"
      className={cn(
        "relative inline-flex h-4.5 w-8 shrink-0 cursor-pointer items-center rounded-full bg-input p-0.5 transition-colors outline-none focus-ring touch-target data-checked:bg-primary data-disabled:cursor-not-allowed data-disabled:opacity-50 dark:not-data-checked:bg-input/80",
        className,
      )}
      {...props}
    >
      <SwitchPrimitive.Thumb
        data-slot="switch-thumb"
        className="block size-3.5 rounded-full bg-background shadow-sm transition-transform data-checked:translate-x-3.5 dark:data-checked:bg-white"
      />
    </SwitchPrimitive.Root>
  )
}
