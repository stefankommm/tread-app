import { cloneElement, isValidElement, type HTMLAttributes, type ReactElement, type ReactNode } from "react"
import { Popover as PopoverPrimitive } from "@base-ui/react/popover"

import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip"
import { useCoarsePointer } from "@/hooks/use-pointer"
import { cn } from "@/lib/utils"

type Side = "top" | "bottom" | "left" | "right"

/** What Toggletip reads and rewrites on a disabled trigger. */
type DisableableProps = { disabled?: boolean; "aria-disabled"?: boolean; onClick?: unknown }

/**
 * A tip that carries information, reachable on touch too. A Tooltip on fine
 * pointers (hover or focus shows it); on coarse pointers, where tooltips
 * never open, a tap on the trigger opens the same content in a small
 * popover (tap again, outside, or Esc to close).
 *
 *   <Toggletip content={disabled ? reason : null}>
 *     <Button variant="outline" size="sm" focusableWhenDisabled disabled={disabled} onClick={confirm}>Mark as confirmed</Button>
 *   </Toggletip>
 *   <Toggletip content={cancellationReason} nativeButton={false}>
 *     <ChipBadge tone="outline">Cancelled</ChipBadge>
 *   </Toggletip>
 *
 * Use it when the tip is the only place something is said: why a button is
 * disabled, a cancellation reason, which event a cell is. A label on an
 * icon button that already has an aria-label stays a plain Tooltip.
 *
 * content: empty (null, undefined, false, "") means no tip right now, e.g. a
 * button that is on. The trigger stays mounted either way (with a mouse), so
 * a focused button that turns off keeps its focus.
 *
 * children: the trigger, one element (or a render function, as Base UI's
 * `render`). A disabled control as the trigger: give it
 * `focusableWhenDisabled` (Base UI Button), so a mouse hover and keyboard
 * focus reach it. On touch a disabled button swallows the tap (Base UI's,
 * even focusableWhenDisabled), so Toggletip renders an element child with
 * `disabled` as enabled for the tip: aria-disabled, its onClick detached.
 * It looks the same. `nativeButton={false}` when the trigger isn't a
 * <button> (a chip, an icon span): Base UI then gives it role="button" and
 * tabIndex.
 */
export function Toggletip({
  content,
  children,
  side = "top",
  nativeButton = true,
  className,
}: {
  content: ReactNode
  children: ReactElement | ((props: HTMLAttributes<HTMLElement>) => ReactElement)
  side?: Side
  /** False when the trigger element isn't a <button>. */
  nativeButton?: boolean
  /** On the tip box. */
  className?: string
}) {
  const coarse = useCoarsePointer()
  const hasTip = content != null && content !== false && content !== ""
  if (!coarse) {
    return (
      <Tooltip disabled={hasTip ? undefined : true}>
        <TooltipTrigger render={children} />
        <TooltipContent side={side} className={className}>{content}</TooltipContent>
      </Tooltip>
    )
  }
  if (!hasTip) return typeof children === "function" ? children({}) : children
  const trigger = isValidElement<DisableableProps>(children) && children.props.disabled
    ? cloneElement(children, { disabled: false, "aria-disabled": true, onClick: undefined })
    : children
  return (
    <PopoverPrimitive.Root>
      <PopoverPrimitive.Trigger nativeButton={nativeButton} render={trigger} />
      <PopoverPrimitive.Portal>
        <PopoverPrimitive.Positioner side={side} sideOffset={6} collisionPadding={8} positionMethod="fixed" className="isolate z-tooltip">
          {/* The tooltip's look (dark box, body text), so the same tip
              reads the same whichever way it opened. */}
          <PopoverPrimitive.Popup
            data-slot="toggletip-content"
            className={cn(
              "w-fit max-w-[min(20rem,calc(100vw-1rem))] origin-(--transform-origin) rounded-md bg-foreground px-3 py-1.5 text-body text-background outline-none data-open:animate-in data-open:fade-in-0 data-open:zoom-in-95 data-closed:animate-out data-closed:fade-out-0 data-closed:zoom-out-95",
              className,
            )}
          >
            {content}
          </PopoverPrimitive.Popup>
        </PopoverPrimitive.Positioner>
      </PopoverPrimitive.Portal>
    </PopoverPrimitive.Root>
  )
}
