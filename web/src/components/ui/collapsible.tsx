// Ported in part from Siteplane UI (© 2026 Lukas van Uden, Siteplane UI License): see THIRD-PARTY-NOTICES.md.
import { Collapsible as CollapsiblePrimitive } from "@base-ui/react/collapsible"

import { cn } from "@/lib/utils"

/**
 * One fold (Base UI Collapsible): a trigger and a panel whose height slides
 * open and shut in 200ms. Base UI wires aria-expanded / aria-controls and
 * marks the trigger `data-panel-open` while open (turn a chevron with
 * `group-data-[panel-open]:rotate-90`).
 *
 *   <Collapsible open={open} onOpenChange={setOpen}>
 *     <CollapsibleTrigger className="group flex items-center gap-1">…<ChevronRight /></CollapsibleTrigger>
 *     <CollapsiblePanel>…</CollapsiblePanel>
 *   </Collapsible>
 *
 * The trigger is unstyled (it is a button; style it or pass `render`). A
 * closed panel is unmounted unless it has `keepMounted`.
 */
export function Collapsible(props: CollapsiblePrimitive.Root.Props) {
  return <CollapsiblePrimitive.Root data-slot="collapsible" {...props} />
}

export function CollapsibleTrigger(props: CollapsiblePrimitive.Trigger.Props) {
  return <CollapsiblePrimitive.Trigger data-slot="collapsible-trigger" {...props} />
}

export function CollapsiblePanel({ className, ...props }: CollapsiblePrimitive.Panel.Props & { className?: string }) {
  return (
    <CollapsiblePrimitive.Panel
      data-slot="collapsible-panel"
      className={cn(
        "h-(--collapsible-panel-height) overflow-hidden transition-[height] duration-200 ease-collapse data-starting-style:h-0 data-ending-style:h-0 motion-reduce:transition-none",
        className,
      )}
      {...props}
    />
  )
}
