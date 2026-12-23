import * as React from "react"
import { Popover as PopoverPrimitive } from "@base-ui/react/popover"

import { cn } from "@/lib/utils"

function Popover({ ...props }: PopoverPrimitive.Root.Props) {
  return <PopoverPrimitive.Root data-slot="popover" {...props} />
}

function PopoverTrigger({ ...props }: PopoverPrimitive.Trigger.Props) {
  return <PopoverPrimitive.Trigger data-slot="popover-trigger" {...props} />
}

/** `padding`: "default" p-4 gap-3 (content), "list" p-1 (rows), "none" p-0. */
const PADDING = { default: "gap-3 p-4", list: "gap-0 p-1", none: "gap-0 p-0" } as const

/**
 * The floating panel (Siteplane's popover): rounded-xl, the floating
 * shadow, no ring; 150ms in, 100ms out. 288px wide by default; a caller's
 * className (w-*, p-*, gap-*) still wins over `padding`.
 *
 *   <PopoverContent>
 *     <PopoverHeader><PopoverTitle>…</PopoverTitle><PopoverDescription>…</PopoverDescription></PopoverHeader>
 *     …
 *   </PopoverContent>
 *   <PopoverContent padding="none" className="w-auto"><Calendar … /></PopoverContent>
 */
function PopoverContent({
  className,
  align = "center",
  alignOffset = 0,
  side = "bottom",
  sideOffset = 4,
  collisionPadding,
  anchor,
  padding = "default",
  ...props
}: PopoverPrimitive.Popup.Props &
  Pick<
    PopoverPrimitive.Positioner.Props,
    "align" | "alignOffset" | "side" | "sideOffset" | "collisionPadding" | "anchor"
  > & { padding?: keyof typeof PADDING }) {
  return (
    <PopoverPrimitive.Portal>
      <PopoverPrimitive.Positioner
        positionMethod="fixed"
        align={align}
        alignOffset={alignOffset}
        side={side}
        sideOffset={sideOffset}
        collisionPadding={collisionPadding}
        anchor={anchor}
        className="isolate z-50"
      >
        {/* Capped to the space Base UI measured on the chosen side (as
            dropdown-menu does): on a phone a tall popover used to run off
            screen. Inner scroll lists shrink first; the popup scrolls last.
            Never wider than the screen either: Base UI can shift a popup
            into view but not narrow it, and w-80 is 320px, nearly
            a whole phone. A caller's max-w-* still wins. */}
        <PopoverPrimitive.Popup
          data-slot="popover-content"
          className={cn(
            "z-50 flex max-h-(--available-height) w-72 max-w-[calc(100vw-1rem)] origin-(--transform-origin) flex-col overflow-x-hidden overflow-y-auto rounded-xl bg-popover text-popover-foreground shadow-floating-md outline-none duration-150 data-[side=bottom]:slide-in-from-top-2 data-[side=inline-end]:slide-in-from-left-2 data-[side=inline-start]:slide-in-from-right-2 data-[side=left]:slide-in-from-right-2 data-[side=right]:slide-in-from-left-2 data-[side=top]:slide-in-from-bottom-2 data-open:animate-in data-open:fade-in-0 data-open:zoom-in-95 data-closed:animate-out data-closed:duration-100 data-closed:fade-out-0 data-closed:zoom-out-95",
            PADDING[padding],
            className
          )}
          {...props}
        />
      </PopoverPrimitive.Positioner>
    </PopoverPrimitive.Portal>
  )
}

function PopoverHeader({ className, ...props }: React.ComponentProps<"div">) {
  return (
    <div
      data-slot="popover-header"
      className={cn("flex flex-col gap-1", className)}
      {...props}
    />
  )
}

function PopoverTitle({ className, ...props }: PopoverPrimitive.Title.Props) {
  return (
    <PopoverPrimitive.Title
      data-slot="popover-title"
      className={cn("text-body font-medium", className)}
      {...props}
    />
  )
}

function PopoverDescription({
  className,
  ...props
}: PopoverPrimitive.Description.Props) {
  return (
    <PopoverPrimitive.Description
      data-slot="popover-description"
      className={cn("text-ui text-muted-foreground", className)}
      {...props}
    />
  )
}

export {
  Popover,
  PopoverContent,
  PopoverDescription,
  PopoverHeader,
  PopoverTitle,
  PopoverTrigger,
}
